param webAppName string

@secure()
param existingSettings object

@secure()
param managedSettings object

resource webApp 'Microsoft.Web/sites@2023-12-01' existing = {
  name: webAppName
}

resource appSettings 'Microsoft.Web/sites/config@2023-12-01' = {
  parent: webApp
  name: 'appsettings'
  properties: union(existingSettings, managedSettings)
}
