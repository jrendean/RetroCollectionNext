// Keep empty daily markers in their own private container in catalog storage.
// The app identity already has Blob Data Contributor rights on this account.
param storageAccountName string

resource catalogStorage 'Microsoft.Storage/storageAccounts@2025-01-01' existing = {
  name: storageAccountName
}
resource service 'Microsoft.Storage/storageAccounts/blobServices@2025-01-01' existing = {
  parent: catalogStorage
  name: 'default'
}
resource quota 'Microsoft.Storage/storageAccounts/blobServices/containers@2025-01-01' = {
  parent: service
  name: 'approvals'
  properties: {publicAccess:'None'}
}

output name string = catalogStorage.name
