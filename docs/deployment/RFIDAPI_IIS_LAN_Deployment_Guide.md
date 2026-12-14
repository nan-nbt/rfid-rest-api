# RFIDAPI IIS LAN Deployment Guide

Deployment guidance for hosting RFIDAPI on IIS on Windows with the 32-bit UHF reader libraries.

## Deployment facts

| Setting | Project value or requirement |
|---|---|
| Target framework | .NET 10 (`net10.0`) |
| Target architecture | x86 (`PlatformTarget` is fixed to `x86`) |
| Native reader libraries | 32-bit DLLs from `libs/` copied to build output |
| ASP.NET Core hosting | Install the .NET 10 Hosting Bundle matching the deployed runtime |
| Reader connectivity | The IIS host must be able to reach the reader over TCP |
| Database | PostgreSQL connection string must be configured for the target environment |
| Authentication | Configure the IAM issuer and expected audience; API endpoints require `default-roles-service` |

Use the .NET 10 Hosting Bundle and a supported Windows/IIS environment. The project targets x86, so the IIS application pool must enable 32-bit applications.

## 1. Configure deployment settings

Do not deploy the placeholder values from `appsettings.json` or commit credentials. Configure these values using deployment-specific environment variables or the approved secret/configuration store:

| Environment variable | Purpose |
|---|---|
| `IamConfig__Authority` | IAM/OIDC issuer URL used to validate token issuer and signing keys |
| `IamConfig__Audience` | Expected JWT audience |
| `ConnectionStrings__PostgresConnection` | PostgreSQL connection string |
| `Kestrel__Endpoints__Http__Url` | Kestrel HTTP binding when not supplied by the host configuration |

Configure the database, IAM issuer, and audience for the actual deployment environment. Keep token validation enabled; the API validates issuer, audience, lifetime, signature, and the required role.

The project has Debug and Release SlowCheetah transforms for `appsettings.json`. Review the transformed publish output and supply real deployment settings securely; do not assume a checked-in configuration file contains deployable production values.

## 2. Publish the application

From the project directory, publish a Release build for Windows x86:

```powershell
dotnet publish RFIDAPI.csproj -c Release -r win-x86 --self-contained false -o C:\inetpub\wwwroot\rfidapi
```

The project targets `net10.0` and x86. Do not switch the deployment to x64: the reader DLLs are 32-bit. Confirm that the publish output contains the application files and required native DLLs before configuring IIS.

## 3. Configure the IIS application pool

1. Create an application pool for RFIDAPI.
2. Set **.NET CLR Version** to **No Managed Code**.
3. Set **Managed pipeline mode** to **Integrated**.
4. Set **Enable 32-Bit Applications** to **True**.
5. Use the least-privileged application-pool identity that can read and execute the published files and access the required network resources. Grant write access only to specific directories if the application needs them; do not grant broad full-control permissions to the whole application directory.

## 4. Configure the IIS site and network access

1. Create an IIS site pointing to the publish directory.
2. Configure an HTTP or HTTPS binding appropriate to the deployment. If TLS terminates at a reverse proxy, ensure forwarded scheme configuration is correct before relying on HTTPS redirection.
3. Permit inbound traffic only on the selected API listener or reverse-proxy port and only from required networks.
4. Ensure the server can reach the RFID reader and PostgreSQL server on their configured ports.

Do not expose the API directly to untrusted networks. All API endpoints require a valid bearer token with the `default-roles-service` role.

## 5. Verify the deployment

1. Confirm the IIS site and application pool start without errors.
2. Open the application root and confirm the interactive console loads.
3. Make an authenticated request with a valid token and verify an expected endpoint response.
4. From a controlled test client, verify a request without a token is rejected and a token without the required role is forbidden.
5. In the approved test environment, connect to a reader and verify the reader operations that the deployment is intended to support.
6. Check IIS, ASP.NET Core Module, application, database, and reader connectivity logs if any check fails. Never include tokens or passwords in shared logs.

OpenAPI is mapped only when `ASPNETCORE_ENVIRONMENT` is `Development`; the project does not configure Swagger UI. Do not enable development diagnostics in production.

## 6. Update the deployment

Publish the new Release output, then update the IIS deployment using the site's approved maintenance procedure. If stopping the application pool is required, stop it before replacing files and restart it after the update. Verify the site and an authenticated API request after deployment.

## Operational notes

- Reader connections are stored in process memory and are not shared between application instances. The connection manager's client and reader checks are not a distributed lock; use a single instance unless cross-instance coordination is added.
- The application uses PostgreSQL for `sample_barcode`; this repository does not include a schema migration. See the [API guide](../user/RFIDAPI_User_Guide.md) for the table mapping and endpoint behavior.
- The native reader DLLs require Windows x86. Building or running the API on a platform that cannot load these libraries does not verify physical reader operations.
- See the [README](../../README.md) for project setup and the [API guide](../user/RFIDAPI_User_Guide.md) for endpoint parameters and response formats.
