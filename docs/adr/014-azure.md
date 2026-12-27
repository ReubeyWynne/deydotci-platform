# 014 — Run a first deployment on one small Azure machine

**Superseded by [015](015-fly.md)**

It never ran. On 27 December 2026 Azure gave the new subscription no quota for this machine in Sweden, and then refused another region because it was "currently not accepting new customers". The scripts and the runbook are in the history of this repository, before the change that added 015.

## Context

Deyci asked on 27 December 2026 for a deployment on Azure that is as cheap as possible. Deyci expects to try it for about 20 minutes at a time, after an occasional update. This record assumes that no customer's data goes on it. It isn't a design for customers.

Six programs must run: the three hosts, PostgreSQL, OpenBao and a proxy with HTTPS. Two things rule out hosting that stops between requests. The pages hold a stream to the API all the time, as [ADR 013](013-live-pages.md) says, and Wolverine checks the database for stored work.

## Decision

1. **One virtual machine runs everything in containers.** It has two cores and 4 GB of memory, in Sweden Central, which is in the EU.
2. **The machine stops one hour after each start, and a person starts it when they need it.** Deyci asked for this. The machine asks Azure to deallocate it, with a right that covers only that and only itself. It then costs only its disk and its address.
3. **Microsoft Entra signs people in.** Every Azure account has a directory, and this use of it is free. Keycloak stays a development tool, because it needs more memory and its accounts here are public.
4. **The machine fetches new images itself.** GitHub builds them after each merge that passes all tests. GitHub therefore needs no access to Azure.
5. **The pages and the identity host share one name and use ports 443 and 8443.** Azure gives a machine one free name, so this needs no domain of our own.

## Options

The prices are in US dollars a month without tax, for 730 hours. Public price lists gave them on 27 December 2026. Microsoft's own price service couldn't be reached from where this was written, so check them in the [Azure calculator](https://azure.microsoft.com/pricing/calculator/).

| Option | Cost | Why |
|---|---|---|
| **One 4 GB machine, started eight times a month for an hour** | **About $6.40** | $0.31 for the machine, $2.40 for the disk and $3.65 for the address |
| The same machine all the time | About $34 | The machine then costs $28.40 |
| A 1 GB machine all the time | About $13 | It is too small. The containers alone used about 600 MB after a short session, before the operating system and Docker |
| Azure Container Apps and Azure's PostgreSQL | $40 or more, as an estimate | The smallest database server costs about $12 to $14 before storage. The hosts can't stop between requests, so they are charged all month. OpenBao also needs a real disk, which Container Apps doesn't offer |

The [machine's hourly price](https://www.azurespeed.com/AzureVmPricing/Standard_B2als_v2) is $0.0389 in Sweden Central, $0.0408 in North Europe and $0.0425 in UK South. The [disk's price](https://techcommunity.microsoft.com/blog/azurestorageblog/cost-saving-with-standard-ssd-billing-caps/3758792) is Microsoft's for Central US, and the [address's price](https://dev.to/controlcloud/azure-you-deleted-the-vm-and-the-nic-kept-the-public-ip-still-billing-and-it-will-not-delete-225o) is for East US. The first 100 GB of outgoing traffic each month [are free](https://azure.microsoft.com/en-gb/pricing/details/bandwidth/). A new Azure account also gets $200 of credit for its first 30 days.

## Consequences

- **One failure stops everything**, and each update interrupts the platform for some seconds.
- **There are no backups.** Losing the disk loses the data and the keys.
- **OpenBao unlocks itself with a key on the same disk.** This departs from [the production setup](../operations/openbao.md), so encryption protects a copied database here, and not a copied disk.
- **Port 8443 may be blocked** in some company networks. A domain of our own would remove the second port.

## Before it holds a customer's data

Backups in another place, with OpenBao's key apart from them. Three OpenBao nodes, or another way to unlock it that isn't on the same disk. A second machine for each host, or a service that replaces a failed one. An audit file for OpenBao, and alerts.

## Check

`deploy/azure/server` ran on 27 December 2026 with the published settings, with Keycloak in place of Microsoft Entra. A browser signed in, provisioned an organisation, recorded a confidential detail and revealed it. A second installation kept the session and the detail. The `publish` job checks that the API starts as a production host before it publishes the images. The request to stop ran against a stand-in for Azure, which refused it once and then accepted it. Nothing has run on Azure yet.
