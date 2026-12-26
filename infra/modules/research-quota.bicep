// Keep the shared five-slot counter separate from private inventory storage.
// Only empty slot markers exist here. No prompts, item IDs, responses or photos.
param counterName string
param subnet string
param appPrincipalId string
param developerId string

resource meter 'Microsoft.Storage/storageAccounts@2025-01-01' = {
  name: counterName
  location: 'westus3'
  kind: 'StorageV2'
  sku: {name:'Standard_LRS'}
  properties: {
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    allowSharedKeyAccess: false
    defaultToOAuthAuthentication: true
    allowBlobPublicAccess: false
    allowCrossTenantReplication: false
    accessTier: 'Hot'
    networkAcls: {
      defaultAction: 'Deny'
      bypass: 'None'
      virtualNetworkRules: [
        { id: subnet, action: 'Allow' }
      ]
    }
  }
}
resource service 'Microsoft.Storage/storageAccounts/blobServices@2025-01-01' = {
  parent: meter
  name: 'default'
}
resource quota 'Microsoft.Storage/storageAccounts/blobServices/containers@2025-01-01' = {
  parent: service
  name: 'approvals'
  properties: {publicAccess:'None'}
}

var blobWriter = subscriptionResourceId('Microsoft.Authorization/roleDefinitions','ba92f5b4-2d11-453d-a403-e96b0029c9fe')
var users = [
  { id: appPrincipalId, kind: 'ServicePrincipal' }
  { id: developerId, kind: 'User' }
]
resource grants 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for u in users: {
  scope: quota
  name: guid(quota.id,u.id,blobWriter)
  properties: {
    principalId: u.id
    principalType: u.kind
    roleDefinitionId: blobWriter
  }
}]
output name string = meter.name
