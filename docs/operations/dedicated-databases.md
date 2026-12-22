# Approve or decline a dedicated database

A founder can ask for a dedicated database when they provision an organisation. The platform creates nothing for that organisation until staff approve the request. Organisations in the shared database need no approval.

Staff answer with a command on the platform's host. It needs the same settings as the running server, so run it inside the server's container, where they are already set.

1. List the requests that wait. Each line shows the request's ID, when it was made, the organisation's name and the founder's name.

   ```sh
   docker exec <platform container> dotnet Deydotci.Platform.dll dedicated
   ```

2. Approve or decline one, with your own name.

   ```sh
   docker exec <platform container> dotnet Deydotci.Platform.dll dedicated approve <request> --by "Your name"
   docker exec <platform container> dotnet Deydotci.Platform.dll dedicated decline <request> --by "Your name"
   ```

An approval starts the work and waits up to a minute for the organisation to open. If the command stops before that, the server finishes the work. After a decline, the founder's progress page says that staff declined, and suggests the shared database.

The first answer stands. A later one changes nothing, and the command then shows who decided and exits with an error.

## What the command doesn't do

- **It doesn't check who you are.** Anyone who can run commands on the host can approve, and the name is whatever they type. The request keeps the name, the answer and the time.
- **It doesn't notify anyone.** Staff must list the requests to find new ones, and the founder must open the progress page to see the answer.

For local development, run the command from `src/Deydotci.Platform` while the AppHost runs:

```sh
ASPNETCORE_ENVIRONMENT=Development dotnet run --no-launch-profile -- dedicated
```
