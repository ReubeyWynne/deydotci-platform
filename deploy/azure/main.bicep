// One small Linux machine that runs everything. setup.sh deploys this file and then installs the platform on the machine.

@description('The region. Sweden Central is in the EU and was the cheapest one that we compared.')
param location string = resourceGroup().location

@description('The size of the machine. The platform needs about 800 MB after some use, so 1 GB is too small.')
param size string = 'Standard_B2als_v2'

@description('When the machine stops each day, as HHmm in UK time. Leave it empty to run all the time.')
param shutdownTime string = '2300'

@description('Azure requires a key, although no port for SSH is open.')
param sshPublicKey string

var name = 'deydotci'

resource firewall 'Microsoft.Network/networkSecurityGroups@2024-05-01' = {
  name: name
  location: location
  properties: {
    securityRules: [
      {
        name: 'web'
        properties: {
          priority: 100
          direction: 'Inbound'
          access: 'Allow'
          protocol: 'Tcp'
          sourceAddressPrefix: 'Internet'
          sourcePortRange: '*'
          destinationAddressPrefix: '*'
          // Port 80 redirects to HTTPS and renews the certificate. The pages use 443, and the identity host uses 8443.
          destinationPortRanges: ['80', '443', '8443']
        }
      }
    ]
  }
}

resource network 'Microsoft.Network/virtualNetworks@2024-05-01' = {
  name: name
  location: location
  properties: {
    addressSpace: { addressPrefixes: ['10.0.0.0/24'] }
    subnets: [
      {
        name: 'default'
        properties: { addressPrefix: '10.0.0.0/24', networkSecurityGroup: { id: firewall.id } }
      }
    ]
  }
}

// A fixed address keeps the name and its certificate while the machine is stopped.
resource address 'Microsoft.Network/publicIPAddresses@2024-05-01' = {
  name: name
  location: location
  sku: { name: 'Standard' }
  properties: {
    publicIPAllocationMethod: 'Static'
    dnsSettings: { domainNameLabel: '${name}-${uniqueString(resourceGroup().id)}' }
  }
}

resource card 'Microsoft.Network/networkInterfaces@2024-05-01' = {
  name: name
  location: location
  properties: {
    ipConfigurations: [
      {
        name: 'default'
        properties: { subnet: { id: network.properties.subnets[0].id }, publicIPAddress: { id: address.id } }
      }
    ]
  }
}

resource machine 'Microsoft.Compute/virtualMachines@2024-07-01' = {
  name: name
  location: location
  properties: {
    hardwareProfile: { vmSize: size }
    securityProfile: { securityType: 'TrustedLaunch', uefiSettings: { secureBootEnabled: true, vTpmEnabled: true } }
    storageProfile: {
      imageReference: { publisher: 'Canonical', offer: 'ubuntu-24_04-lts', sku: 'server', version: 'latest' }
      osDisk: {
        name: name
        createOption: 'FromImage'
        diskSizeGB: 32
        managedDisk: { storageAccountType: 'StandardSSD_LRS' }
        // The databases are on this disk, so deleting the machine alone keeps it.
        deleteOption: 'Detach'
      }
    }
    osProfile: {
      computerName: name
      #disable-next-line adminusername-should-not-be-literal
      adminUsername: name
      linuxConfiguration: {
        disablePasswordAuthentication: true
        ssh: { publicKeys: [{ path: '/home/${name}/.ssh/authorized_keys', keyData: sshPublicKey }] }
      }
    }
    networkProfile: { networkInterfaces: [{ id: card.id }] }
  }
}

// Azure requires this name. A machine that stops this way costs nothing but its disk and its address.
resource shutdown 'Microsoft.DevTestLab/schedules@2018-09-15' = {
  name: 'shutdown-computevm-${name}'
  location: location
  properties: {
    status: empty(shutdownTime) ? 'Disabled' : 'Enabled'
    taskType: 'ComputeVmShutdownTask'
    dailyRecurrence: { time: empty(shutdownTime) ? '2300' : shutdownTime }
    timeZoneId: 'GMT Standard Time'
    targetResourceId: machine.id
  }
}

output hostName string = address.properties.dnsSettings.fqdn
