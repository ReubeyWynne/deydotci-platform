# Run the platform on Fly.io

One machine runs everything. It starts when somebody opens a page, and stops some minutes after the last page is closed. [ADR 015](../adr/015-fly.md) has the reasons and the costs: about $0.80 a month for eight hours of use. Don't put a customer's data on it.

## Set it up

A browser is enough, also on a phone.

1. Open [Azure Cloud Shell](https://shell.azure.com), choose **Bash** and paste this. Azure only registers the sign-in there, which is free.

   ```sh
   rm -rf deydotci-platform; git clone -q --depth 1 https://github.com/ReubeyWynne/deydotci-platform && deydotci-platform/deploy/fly/setup.sh
   ```

2. Open the address that it shows, and sign in to Fly.io. The script continues by itself.
3. Type `yes`. After some minutes it prints the platform's address and the email domains to sign in with.
4. Save the token that it prints last as the secret `FLY_API_TOKEN` of [this repository](https://github.com/ReubeyWynne/deydotci-platform/settings/secrets/actions/new). Each merge to `main` that passes all tests then goes live by itself.

You must be allowed to register applications in the Azure directory. The person who created an Azure account can do that.

Only people in your own directory can sign in. To let somebody else in, [invite them as a guest](https://portal.azure.com/#view/Microsoft_AAD_UsersAndTenants/UserManagementMenuBlade/~/AllUsers) first. Then run the script again with all the domains:

```sh
EMAIL_DOMAINS="first.example second.example" deydotci-platform/deploy/fly/setup.sh
```

Run the script at least once a year too. It renews the secret of the sign-in, which lasts one year. It keeps the data and people's sessions.

## Use it

Open the platform's address. The first page takes longer while the machine starts.

**An open page keeps the machine running**, because it waits for changes. Close the page when you finish. One that stays open all month would cost about $14.

## Find a problem

Install Fly's command with `curl -L https://fly.io/install.sh | sh`, or use the [dashboard](https://fly.io/apps/deydotci-platform).

```sh
flyctl logs -a deydotci-platform
flyctl status -a deydotci-platform
flyctl machine restart -a deydotci-platform
flyctl ssh console -a deydotci-platform -C 'platform dedicated'
```

The last one lists the organisations that wait for [a dedicated database](dedicated-databases.md). It works only while the machine runs, so open a page first.

| What happens | What to do |
|---|---|
| Fly.io says that the name is taken | Change `app` in `deploy/fly/fly.toml` and run `setup.sh` again. Commit the change, because GitHub reads the same file |
| The `deploy` job says that nothing was deployed | Create a token with `flyctl tokens create deploy -a deydotci-platform -n github -x 8760h`, and save it as `FLY_API_TOKEN`. It lasts one year |
| "None of the providers that are linked to your account can do this" when you reveal a detail | Microsoft didn't state when you signed in. Check the optional claim `auth_time` of the application `deydotci sign-in` |

## Delete everything

This deletes the data too:

```sh
flyctl apps destroy deydotci-platform
az ad app delete --id "$(az ad app list --filter "displayName eq 'deydotci sign-in'" --query '[0].appId' -o tsv)"
```
