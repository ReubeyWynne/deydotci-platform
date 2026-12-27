# Run the platform on Azure

One small machine runs everything. [ADR 014](../adr/014-azure.md) has the reasons and the costs: about $6.40 a month for eight starts of an hour each. About $6 of that is charged even if it never starts. Don't put a customer's data on it, because it has no backups.

## Set it up

A browser is enough, also on a phone.

1. Wait until the `publish` job of the latest run on `main` has finished. Then make its three images public, because GitHub makes new ones private. Open each page, choose **Change visibility** and then **Public**. They hold only what this public repository holds.
   - [deydotci-identity](https://github.com/users/ReubeyWynne/packages/container/deydotci-identity/settings)
   - [deydotci-platform](https://github.com/users/ReubeyWynne/packages/container/deydotci-platform/settings)
   - [deydotci-web](https://github.com/users/ReubeyWynne/packages/container/deydotci-web/settings)
2. Open [Azure Cloud Shell](https://shell.azure.com), choose **Bash** and paste this:

   ```sh
   rm -rf deydotci-platform; git clone -q --depth 1 https://github.com/ReubeyWynne/deydotci-platform && deydotci-platform/deploy/azure/setup.sh
   ```

3. Type `yes` when it shows the right subscription. After some minutes it prints the platform's address and the email domains to sign in with.

You need to be an owner of the subscription, because the script gives the machine the right to stop itself, and to be allowed to register applications in its directory. The person who created an Azure account can do both.

Only people in your own directory can sign in. To let somebody else in, [invite them as a guest](https://portal.azure.com/#view/Microsoft_AAD_UsersAndTenants/UserManagementMenuBlade/~/AllUsers) first, and add their email domain to `EMAIL_DOMAINS`.

## Start and stop it

The machine stops **one hour after each start**, also while somebody uses it. Start it in the Azure app on a phone, in the [portal](https://portal.azure.com/#browse/Microsoft.Compute%2FVirtualMachines), or in Cloud Shell:

```sh
az vm start -g deydotci -n deydotci
az vm deallocate -g deydotci -n deydotci
```

The platform answers about a minute or two after the start. To get another hour while it runs, use the `run` command from [Find a problem](#find-a-problem):

```sh
run 'systemctl restart deydotci-stop.timer'
```

Azure charges for a machine until it is *deallocated*, and one that only shuts down from the inside keeps costing money. The machine therefore asks Azure to deallocate it. It asks again every five minutes until that works. If it can't ask at all, Azure stops it at 04:00 UK time.

## Change a setting

Run `setup.sh` again with the settings below. It keeps the data, the secrets and people's sessions. State every setting that you changed before, because the script doesn't remember them.

| Setting | Meaning | Without it |
|---|---|---|
| `RUN_MINUTES` | How many minutes the machine runs after each start, or `never` to keep it running | `60` |
| `SIZE` | The size of the machine. A change restarts it | `Standard_B2als_v2` |
| `LOCATION` | The region of a new machine | `swedencentral` |
| `EMAIL_DOMAINS` | The domains that lead to Microsoft's sign-in, with spaces between them | Those of your directory and of your own account |

```sh
RUN_MINUTES=120 deydotci-platform/deploy/azure/setup.sh
```

Run it at least once a year too. It renews the secret of the sign-in, which lasts one year.

## Updates

Each merge to `main` that passes all tests publishes new images. The machine looks for them every ten minutes while it runs, and 30 seconds after it starts. You can therefore merge while it is off. An update stops the platform for some seconds.

A change in `deploy/azure` doesn't reach the machine by itself. Run `setup.sh` again after such a merge.

## Find a problem

No port for SSH is open. Azure runs a command on the machine instead:

```sh
run() { az vm run-command invoke -g deydotci -n deydotci --command-id RunShellScript --query 'value[0].message' -o tsv --scripts "$1"; }
run 'cd /opt/deydotci && docker compose ps -a'
run 'cd /opt/deydotci && docker compose logs --tail 50 platform'
run 'cd /opt/deydotci && docker compose exec -T platform dotnet Deydotci.Platform.dll dedicated'
```

The last one lists the organisations that wait for [a dedicated database](dedicated-databases.md).

| What happens | What to do |
|---|---|
| Azure answers `SkuNotAvailable` or `QuotaExceeded` | Set `LOCATION=northeurope`, or another `SIZE` with 4 GB. When the group `deydotci` already exists in another region, [delete it](#delete-everything) first |
| The browser warns about the certificate | Wait a minute. If it continues, read the logs of `caddy` |
| "None of the providers that are linked to your account can do this" when you reveal a detail | Microsoft didn't state when you signed in. Check the optional claim `auth_time` of the application `deydotci sign-in` |

## Delete everything

This deletes the machine, the databases and every key. Nothing can bring them back.

```sh
az group delete -n deydotci
az ad app delete --id "$(az ad app list --filter "displayName eq 'deydotci sign-in'" --query '[0].appId' -o tsv)"
```

## What hasn't been tested

The setup ran in containers with Keycloak as the provider, and not yet on Azure. These parts are therefore new: `setup.sh` as a whole, the certificate from Let's Encrypt, signing in through Microsoft Entra, whether Azure accepts the machine's request to stop, and whether Entra states the time of a sign-in, which revealing a detail needs.
