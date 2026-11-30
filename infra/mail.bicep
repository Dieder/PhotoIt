param appName string
param dataLocation string = 'Europe'   // data residency, not a region

resource emailService 'Microsoft.Communication/emailServices@2023-03-31' = {
  name: '${appName}-email'
  location: 'global'
  properties: { dataLocation: dataLocation }
}

// Azure-managed domain: instant, but heavily rate limited. Use for dev/test only.
resource domain 'Microsoft.Communication/emailServices/domains@2023-03-31' = {
  parent: emailService
  name: 'AzureManagedDomain'          // fixed name for managed domains
  location: 'global'
  properties: {
    domainManagement: 'AzureManaged'
    userEngagementTracking: 'Disabled'
  }
}

resource sender 'Microsoft.Communication/emailServices/domains/senderUsernames@2023-03-31' = {
  parent: domain
  name: 'donotreply'
  properties: {
    username: 'DoNotReply'
    displayName: 'My App'
  }
}

resource acs 'Microsoft.Communication/communicationServices@2023-03-31' = {
  name: '${appName}-acs'
  location: 'global'
  properties: {
    dataLocation: dataLocation          // must match the email service
    linkedDomains: [ domain.id ]
  }
}

output acsEndpoint string = 'https://${acs.properties.hostName}'
output acsName string = acs.name
output acsId string = acs.id
output senderAddress string = 'DoNotReply@${domain.properties.mailFromSenderDomain}'
