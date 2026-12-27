// From Aspire publish. Regenerate with infra/Generate.ps1.
param location string
param owner string
param ownerName string
param catalogName string
param subnet string

resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: take('sql-${uniqueString(resourceGroup().id)}', 63)
  location: location
  properties: {
    administrators: {
      administratorType: 'ActiveDirectory'
      login: ownerName
      sid: owner
      tenantId: subscription().tenantId
      azureADOnlyAuthentication: true
    }
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
    version: '12.0'
  }
  tags: {
    'aspire-resource-name': 'sql'
  }
}

resource service 'Microsoft.Sql/servers/virtualNetworkRules@2023-08-01' = {
  parent: sql
  name: 'capture-only'
  properties: {
    virtualNetworkSubnetId: subnet
    ignoreMissingVnetServiceEndpoint: false
  }
}

resource Catalog 'Microsoft.Sql/servers/databases@2023-08-01' = {
  name: catalogName
  location: location
  properties: {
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
  parent: sql
}

output fqdn string = sql.properties.fullyQualifiedDomainName
output name string = sql.name
