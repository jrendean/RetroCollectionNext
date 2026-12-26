// From Aspire publish. Regenerate with infra/Generate.ps1.
@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

resource capture_identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2024-11-30' = {
  name: take('capture_identity-${uniqueString(resourceGroup().id)}', 128)
  location: location
}

output id string = capture_identity.id

output clientId string = capture_identity.properties.clientId

output principalId string = capture_identity.properties.principalId

output principalName string = capture_identity.name

output name string = capture_identity.name