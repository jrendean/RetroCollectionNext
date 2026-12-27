// From Aspire publish. Regenerate with infra/Generate.ps1.

param storage_outputs_name string

param principalId string

resource storage 'Microsoft.Storage/storageAccounts@2026-06-01' existing = {
  name: storage_outputs_name
}

param catalogName string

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

resource storage_StorageBlobDataContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(owned.id, 'catalog-capture', subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'))
  properties: {
    principalId: principalId
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
    principalType: 'ServicePrincipal'
  }
  scope: owned
}
