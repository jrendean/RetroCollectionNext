import fs from 'node:fs'
import assert from 'node:assert/strict'
import {fileURLToPath} from 'node:url'
process.chdir(fileURLToPath(new URL('.',import.meta.url)))
fs.mkdirSync('modules',{recursive:true})
const moduleText=name=>fs.readFileSync('generated/'+name+'/'+name+'.bicep','utf8').replaceAll('\r','')
const write=(name,data)=>fs.writeFileSync('modules/'+name+'.bicep','// From Aspire publish. Regenerate with infra/Generate.ps1.\n'+data)
const sql=moduleText('sql')
const storage=moduleText('storage')
const roles=moduleText('capture-roles-storage')
const service=moduleText('capture')
assert.match(sql,/tier: 'Basic'/)
assert.match(sql,/capacity: 5/)
assert.match(sql,/azureADOnlyAuthentication: true/)
assert.match(storage,/allowBlobPublicAccess: false/)
assert.match(storage,/allowSharedKeyAccess: false/)
assert.match(storage,/Standard_LRS/)
const host=sql.match(/resource sql 'Microsoft.Sql\/servers@[^]+?(?=\nresource )/)?.[0]
const db=sql.match(/resource Catalog 'Microsoft.Sql\/servers\/databases@[^]+?(?=\noutput )/)?.[0]
assert(host&&db)
const locked=host.replace(/login: .*\.name/,'login: ownerName')
 .replace(/sid: .*\.properties.principalId/,'sid: owner')

// Only a *new* cloud catalog qualifies. Pause instead of buying extra serverless compute.
const data=db.replace("  name: 'RetroCollectionNext'",'  name: catalogName')
 .replace(/  properties: \{[^]*?(?=  parent: sql)/,`  properties: {
    maxSizeBytes: json('34359738368')
    requestedBackupStorageRedundancy: 'Local'
    useFreeLimit: true
    freeLimitExhaustionBehavior: 'AutoPause'
    minCapacity: json('0.5')
    autoPauseDelay: 60
  }
  sku: {
    name: 'GP_S_Gen5'
    tier: 'GeneralPurpose'
    family: 'Gen5'
    capacity: 2
  }
`)
assert.match(data,/  name: catalogName/)
assert.match(data,/useFreeLimit: true/)
assert.match(data,/freeLimitExhaustionBehavior: 'AutoPause'/)
assert.doesNotMatch(locked+data,/BillOverUsage|db_owner|firewallRules|sqlServerAdminManagedIdentity/)
write('sql',`param location string
param owner string
param ownerName string
param catalogName string
param subnet string

${locked}
resource service 'Microsoft.Sql/servers/virtualNetworkRules@2023-08-01' = {
  parent: sql
  name: 'capture-only'
  properties: {
    virtualNetworkSubnetId: subnet
    ignoreMissingVnetServiceEndpoint: false
  }
}

${data}
output fqdn string = sql.properties.fullyQualifiedDomainName
output name string = sql.name
`)
const secure=storage.replace("defaultAction: 'Allow'",`defaultAction: 'Deny'
      bypass: 'None'
      virtualNetworkRules: [
        { id: subnet, action: 'Allow' }
      ]`).replace('    accessTier:',`    supportsHttpsTrafficOnly: true
    accessTier:`)
assert.match(secure,/defaultAction: 'Deny'/)
write('storage','param subnet string\n'+secure)
const grants=roles.match(/resource \w+ 'Microsoft.Authorization\/roleAssignments[^]+?\n\}/g)
const blob=grants.find(r=>r.includes('ba92f5b4-2d11-453d-a403-e96b0029c9fe'))
assert(blob)
const base=roles.slice(0,roles.indexOf(grants[0])).replace(/@description\([^\n]+\nparam location [^\n]+\n/,'')
// A deterministic assignment name allows Azure to preview the role before creating the identity.
const deterministic=blob.replace('guid(storage.id, principalId,',"guid(storage.id, 'catalog-capture',")
assert.match(deterministic,/guid\(storage.id, 'catalog-capture'/)
const scoped=deterministic.replace('guid(storage.id,','guid(owned.id,').replace('scope: storage','scope: owned')
assert.match(scoped,/scope: owned/)
write('blob-role',base+`param catalogName string

resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' existing = {
  parent: storage
  name: 'default'
}

resource owned 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: blobs
  name: catalogName
  properties: {
    publicAccess: 'None'
  }
}

`+scoped+'\n')
write('identity',moduleText('capture-identity'))
// Map exactly the Aspire project's service references and owner parameters to the built-in Linux runtime.
const entries=Array.from(service.matchAll(/name: '([\w_]+)'\s+value: (.+)/g),m=>[m[1],m[2]])
const fields={'ConnectionStrings__Catalog':'sql.outputs.fqdn','ConnectionStrings__photos':'storage.outputs.blobEndpoint',
 Entra__Owner:'owner',Entra__Tenant:'subscription().tenantId',Entra__Client:'client',AZURE_CLIENT_ID:'identity.outputs.clientId',
 ASPNETCORE_ENVIRONMENT:"'Production'",
 Research__Provider:"'AzureOpenAI'",Research__AzureResourceName:"''",Research__Deployment:"'catalog-nano'",
 Research__Enabled:"'false'",Research__CallsPerDay:"'0'",Research__AllowSearch:"'false'"}
const live=new Map([
  ['Research__AzureResourceName','research.outputs.resourceName'],
  ['Research__Deployment','research.outputs.deploymentName'],
  ['Research__Enabled',"'true'"],['Research__CallsPerDay',"'15'"],['Research__AllowSearch',"'true'"]
])
const emitted=Object.entries(fields).map(([name,expression])=>{
  const source=entries.find(e=>e[0]===name)
  assert(source,'Check generated setting: '+name)
  if(name.startsWith('Research__')){
    // Read only known Aspire settings and require safe deployment defaults.
    assert.equal(source[1],expression,'Check research default: '+name)
    expression=live.get(name)??expression
  }
  if(name.endsWith('Catalog')){
     assert.match(source[1],/Database=RetroCollectionNext/i)
     expression=source[1].replace(/Database=RetroCollectionNext/i,'Database=${catalogName}')
       .replace(/\$\{sql_[^}]+\}/,'${sql.outputs.fqdn}').replace(/Active Directory Default/i,'Active Directory Managed Identity')
  }
  return `  { name: '${name}', value: ${expression} }`
})
const identityName=moduleText('capture-identity').match(/^  name: (.+)$/m)?.[1]
assert(identityName)
const template=fs.readFileSync('catalog.template','utf8')
fs.writeFileSync('catalog.bicep',template.replace('// IDENTITY NAME',identityName).replace('// ASPIRE CONNECTIONS',emitted.join('\n')))
