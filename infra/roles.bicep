@description('Name of the Azure Communication Services resource.')
param acsName string

@description('Principal ID of the App Service managed identity.')
param principalId string

resource acs 'Microsoft.Communication/communicationServices@2023-03-31' existing = {
  name: acsName
}

var emailServiceOwnerRoleId = '09976791-48a7-449e-bb21-39d1a415f350'

resource acsEmailRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: acs
  name: guid(acs.id, principalId, emailServiceOwnerRoleId)
  properties: {
    principalId: principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', emailServiceOwnerRoleId)
  }
}
