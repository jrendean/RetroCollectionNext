// Consumption only. The caller supplies the existing user-assigned identity and catalog owner.
param accountName string
param appPrincipalId string
param developerId string

resource account 'Microsoft.CognitiveServices/accounts@2025-06-01' = {
  name: accountName
  location: 'westus3'
  kind: 'OpenAI'
  sku: { name: 'S0' }
  properties: {
    customSubDomainName: accountName
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
    networkAcls: { defaultAction: 'Allow' }
  }
}

resource model 'Microsoft.CognitiveServices/accounts/deployments@2025-06-01' = {
  parent: account
  name: 'catalog-nano'
  sku: { name: 'GlobalStandard', capacity: 250 }
  properties: {
    model: { format: 'OpenAI', name: 'gpt-5-nano', version: '2025-08-07' }
    versionUpgradeOption: 'NoAutoUpgrade'
  }
}

var openAiUser = subscriptionResourceId('Microsoft.Authorization/roleDefinitions','5e0bd9bd-7b93-4f28-af87-19fc36ad61bd')
var callers = [
  { principal: appPrincipalId, kind: 'ServicePrincipal' }
  { principal: developerId, kind: 'User' }
]
resource inference 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for caller in callers: {
  name: guid(account.id,caller.principal,openAiUser)
  scope: account
  properties: {
    principalId: caller.principal
    principalType: caller.kind
    roleDefinitionId: openAiUser
  }
}]
output resourceName string = account.name
output deploymentName string = model.name
