// Hosts Photo It on Azure App Service with Application Insights.
// Deploy at resource group scope into the resource group that contains the existing Cosmos DB account.
targetScope = 'resourceGroup'

@description('Azure region for the new resources. Defaults to the storage account region; B1 quota is unavailable in West US 2 for this subscription.')
param location string = 'swedencentral'

@description('Base name used for new resources.')
@minLength(3)
@maxLength(20)
param appName string = 'photoit'

@description('Existing Azure Cosmos DB account used by the app (must be in this resource group).')
param cosmosAccountName string = 'photoitadmin'

@description('Existing storage account that holds album photos until the migration is verified.')
param storageAccountName string = 'saaiagentsworkflow'

@description('Use the new PhotoIt-owned storage account after the photo migration has been verified.')
param usePhotoStorage bool = false

@description('Blob container for photos.')
param photoContainerName string = 'photos'

@allowed(['F1', 'B1', 'P0v3'])
@description('App Service plan SKU.')
param appServiceSkuName string = 'F1'

@description('Google OAuth client id. Leave empty to disable Google sign-in.')
param googleClientId string = ''

@secure()
@description('Google OAuth client secret.')
param googleClientSecret string = ''

@description('LinkedIn OpenID Connect client ID. Supply both LinkedIn parameters to update them; otherwise existing settings are preserved.')
param linkedInClientId string = ''

@secure()
@description('LinkedIn OpenID Connect client secret.')
param linkedInClientSecret string = ''

@description('Base URL of the VisionEngine API used for AI photo editing. Leave empty to disable the feature.')
param visionEngineBaseUrl string = ''

@description('VisionEngine API scope, e.g. api://{api-client-id}/.default.')
param visionEngineScope string = ''

@description('Entra tenant of the app registration PhotoIt uses to call VisionEngine.')
param visionEngineTenantId string = ''

@description('Client id of the app registration PhotoIt uses to call VisionEngine.')
param visionEngineClientId string = ''

@secure()
@description('Client secret of the app registration PhotoIt uses to call VisionEngine.')
param visionEngineClientSecret string = ''

var suffix = uniqueString(resourceGroup().id)
var webAppName = '${appName}-web-${suffix}'
var photoStorageAccountName = 'photoit${uniqueString(resourceGroup().id)}'
var appStorageAccountName = usePhotoStorage ? photoStorageAccountName : storageAccountName
var blobContributorRoleId = 'ba92f5b4-2d11-453d-a403-e96b0029c9fe'
var acsEmailServiceOwnerRoleId = '09976791-48a7-449e-bb21-39d1a415f350'

resource cosmos 'Microsoft.DocumentDB/databaseAccounts@2024-05-15' existing = {
  name: cosmosAccountName
}

resource photoStorage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: photoStorageAccountName
  location: location
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    supportsHttpsTrafficOnly: true
    minimumTlsVersion: 'TLS1_2'
    allowBlobPublicAccess: false
  }
}

// Browser uploads PUT directly to Blob Storage with a backend-issued SAS from the app origin.
resource photoBlobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: photoStorage
  name: 'default'
  properties: {
    cors: {
      corsRules: [
        {
          allowedOrigins: ['https://${webApp.properties.defaultHostName}']
          allowedMethods: ['PUT', 'OPTIONS']
          allowedHeaders: ['content-type', 'x-ms-blob-type', 'x-ms-version']
          exposedHeaders: ['x-ms-request-id', 'x-ms-version', 'etag']
          maxAgeInSeconds: 3600
        }
      ]
    }
  }
}

resource photoContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = {
  parent: photoBlobService
  name: photoContainerName
  properties: {
    publicAccess: 'None'
  }
}

resource logAnalytics 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${appName}-logs-${suffix}'
  location: location
  properties: {
    sku: {
      name: 'PerGB2018'
    }
    retentionInDays: 30
  }
}

resource appInsights 'Microsoft.Insights/components@2020-02-02' = {
  name: '${appName}-insights'
  location: location
  kind: 'web'
  properties: {
    Application_Type: 'web'
    WorkspaceResourceId: logAnalytics.id
  }
}

module mail 'mail.bicep' = {
  name: 'email-resources'
  params: {
    appName: appName
  }
}

resource plan 'Microsoft.Web/serverfarms@2025-03-01' = {
  name: '${appName}-plan'  
  location: location
  kind: 'linux'
  sku: {
    name: appServiceSkuName
     tier: appServiceSkuName == 'F1' ? 'Free' : null 
  }
  properties: {
    reserved: true
    asyncScalingEnabled: false
  }
}

resource webApp 'Microsoft.Web/sites@2023-12-01' = {
  name: webAppName
  location: location
  kind: 'app,linux'
  identity: {
    type: 'SystemAssigned'
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      healthCheckPath: '/health'
      alwaysOn: appServiceSkuName != 'F1'
      webSocketsEnabled: true // Required by Blazor Server
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
    }
  }
}

// Read after site creation, outside the nested deployment that writes appsettings.
module appSettings 'app-settings.bicep' = {
  name: 'app-settings'
  params: {
    webAppName: webApp.name
    existingSettings: list('${webApp.id}/config/appsettings', '2023-12-01').properties
    managedSettings: union({
      ASPNETCORE_ENVIRONMENT: 'Development'
      APPLICATIONINSIGHTS_CONNECTION_STRING: appInsights.properties.ConnectionString
      Email__Endpoint: mail.outputs.acsEndpoint
      Email__Sender: mail.outputs.senderAddress
      CosmosdbConnection: cosmos.listConnectionStrings().connectionStrings[0].connectionString
      AzureStorage__AccountName: appStorageAccountName
      AzureStorage__AccountUri: 'https://${appStorageAccountName}.blob.${environment().suffixes.storage}/'
      AzureStorage__ContainerName: photoContainerName
      Google__ClientId: googleClientId
      Google__ClientSecret: googleClientSecret
      VisionEngine__BaseUrl: visionEngineBaseUrl
      VisionEngine__Scope: visionEngineScope
      VisionEngine__TenantId: visionEngineTenantId
      VisionEngine__ClientId: visionEngineClientId
      VisionEngine__ClientSecret: visionEngineClientSecret
    }, !empty(linkedInClientId) && !empty(linkedInClientSecret) ? {
      LinkedIn__ClientId: linkedInClientId
      LinkedIn__ClientSecret: linkedInClientSecret
    } : {})
  }
}

output webAppName string = webApp.name
output webAppUrl string = 'https://${webApp.properties.defaultHostName}'
output appInsightsName string = appInsights.name
output photoStorageAccountName string = photoStorage.name
output photoStorageAccountId string = photoStorage.id
output photoContainerName string = photoContainer.name
output appServicePrincipalId string = webApp.identity.principalId
output storageBlobDataContributorRoleDefinitionId string = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', blobContributorRoleId)
output acsName string = mail.outputs.acsName
output acsResourceId string = mail.outputs.acsId
output acsEmailServiceOwnerRoleDefinitionId string = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', acsEmailServiceOwnerRoleId)
