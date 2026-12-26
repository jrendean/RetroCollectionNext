// Single-owner West US 3 overlay for Aspire's identity, SQL, Blob and API resources.
// Deploy only to the specified, existing resource group. No subscription deployment required.
@allowed(['westus3'])
param location string = 'westus3'
param owner string
param ownerName string
param client string
@allowed(['', 'retrocollection.app'])
param verifiedHost string = ''
var suffix = uniqueString(resourceGroup().id)
var siteName = 'retro-${suffix}'
var host = '${siteName}.azurewebsites.net'
resource lan 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: 'retro-${suffix}'
  location: location
  properties: {
    addressSpace: { addressPrefixes: [ '10.159.80.0/24' ] }
    subnets: [
      {
        name: 'capture'
        properties: {
          addressPrefix: '10.159.80.0/26'
          delegations: [
            {
              name: 'web'
              properties: { serviceName: 'Microsoft.Web/serverFarms' }
            }
          ]
          serviceEndpoints: [
            { service: 'Microsoft.Sql' }
            { service: 'Microsoft.Storage' }
          ]
        }
      }
    ]
  }
}
var subnet = resourceId('Microsoft.Network/virtualNetworks/subnets',lan.name,'capture')
module sql 'modules/sql.bicep' = {
  name: 'catalog-sql'
  params: {
    location: location
    owner: owner
    ownerName: ownerName
    subnet: subnet
  }
}
module identity 'modules/identity.bicep' = {
  name: 'catalog-identity'
  params: {location:location}
}
module storage 'modules/storage.bicep' = {
  name: 'catalog-storage'
  params: {location:location,subnet:subnet}
}
module rights 'modules/blob-role.bicep' = {
  name: 'catalog-blob-rights'
  params: {
    storage_outputs_name: storage.outputs.name
    principalId: identity.outputs.principalId
  }
}
module research 'modules/research.bicep' = {
  name: 'catalog-ai-nano'
  params: {
    accountName: 'ai-${siteName}'
    appPrincipalId: identity.outputs.principalId
    developerId: owner
  }
}
module counter 'modules/research-quota.bicep' = {
  name: 'catalog-research-meter'
  params: {
    counterName: 'quota${suffix}'
    subnet: subnet
    appPrincipalId: identity.outputs.principalId
    developerId: owner
  }
}
resource plan 'Microsoft.Web/serverfarms@2024-11-01' = {
  name: 'plan-${suffix}'
  location: location
  kind: 'linux'
  sku: { name:'B1', tier:'Basic', capacity:1 }
  properties: {reserved:true}
}
var identityName = take('capture_identity-${uniqueString(resourceGroup().id)}', 128)
var appSettings = [
      { name: 'ConnectionStrings__Catalog', value: 'Server=tcp:${sql.outputs.fqdn},1433;Encrypt=True;Authentication="Active Directory Managed Identity";Database=RetroCollectionNext' }
  { name: 'ConnectionStrings__photos', value: storage.outputs.blobEndpoint }
  { name: 'Entra__Owner', value: owner }
  { name: 'Entra__Tenant', value: subscription().tenantId }
  { name: 'Entra__Client', value: client }
  { name: 'AZURE_CLIENT_ID', value: identity.outputs.clientId }
  { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
  { name: 'Research__Provider', value: 'AzureOpenAI' }
  { name: 'Research__AzureResourceName', value: research.outputs.resourceName }
  { name: 'Research__QuotaAccount', value: counter.outputs.name }
  { name: 'Research__Deployment', value: research.outputs.deploymentName }
  { name: 'Research__Enabled', value: 'true' }
  { name: 'Research__CallsPerDay', value: '5' }
  { name: 'Research__AllowSearch', value: 'true' }
    { name: 'PublicHost', value: empty(verifiedHost) ? host : verifiedHost }
    { name: 'WEBSITE_RUN_FROM_PACKAGE', value: '1' }
    { name: 'ASPNETCORE_FORWARDEDHEADERS_ENABLED', value: 'false' }
    { name: 'WEBSITE_VNET_ROUTE_ALL', value: '0' }
    { name: 'SCM_DO_BUILD_DURING_DEPLOYMENT', value: 'false' }
    { name: 'ASPNETCORE_DETAILEDERRORS', value: 'false' }
]
resource site 'Microsoft.Web/sites@2024-11-01' = {
  name: siteName
  location: location
  kind: 'app,linux'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${resourceId('Microsoft.ManagedIdentity/userAssignedIdentities', identityName)}': {}
    }
  }
  properties: {
    serverFarmId: plan.id
    virtualNetworkSubnetId: subnet
    httpsOnly: true
    publicNetworkAccess: 'Enabled'
    clientAffinityEnabled: false
    siteConfig: {
      appSettings: appSettings
      linuxFxVersion: 'DOTNETCORE|10.0'
      minTlsVersion: '1.2'
      scmMinTlsVersion: '1.2'
      ftpsState: 'Disabled'
      alwaysOn: true
      http20Enabled: true
      remoteDebuggingEnabled: false
      numberOfWorkers: 1
    }
  }
  dependsOn:[rights]
}
resource noFtp 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-11-01' = {
  parent: site
  name: 'ftp'
  properties: {allow:false}
}
resource noBasic 'Microsoft.Web/sites/basicPublishingCredentialsPolicies@2024-11-01' = {
  parent: site
  name: 'scm'
  properties: {allow:false}
}
output ownerUrl string = 'https://${host}'
output webApp string = site.name
output databaseServer string = sql.outputs.name
output databaseEndpoint string = sql.outputs.fqdn
output catalogIdentity string = identity.outputs.principalId
output storageAccount string = storage.outputs.name
