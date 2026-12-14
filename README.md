# RFIDAPI

RFIDAPI is a .NET 10 ASP.NET Core API for Windows x86 UHF RFID readers. It provides reader operations, production and warehouse workflows, and sample-barcode management.

See the [main methods API guide](docs/user/RFIDAPI_User_Guide.md) and [IIS deployment guide](docs/deployment/RFIDAPI_IIS_LAN_Deployment_Guide.md) for current documentation.

## Requirements

- .NET 10 SDK
- Windows x86-compatible runtime; the native reader DLLs are 32-bit
- PostgreSQL database with a sample_barcode table
- IAM / Keycloak issuer and a client with the default-roles-service role
- Network access to the UHF reader

## Setup

Set deployment-specific values in appsettings.json or environment variables. Do not commit credentials or tokens.

| Configuration | Purpose |
|---|---|
| IamConfig:Authority | OIDC issuer URL; must match the JWT iss claim |
| IamConfig:Audience | Expected JWT audience |
| ConnectionStrings:PostgresConnection | PostgreSQL connection string |
| Kestrel:Endpoints:Http:Url | HTTP binding address |

Example configuration:

~~~json
{
  "IamConfig": {
    "Authority": "https://iam.example.com/realms/your-realm",
    "Audience": "your-api-audience"
  },
  "ConnectionStrings": {
    "PostgresConnection": "Host=<host>;Port=5432;Database=<db>;Username=<user>;Password=<password>"
  },
  "Kestrel": {
    "Endpoints": {
      "Http": {
        "Url": "http://localhost:5083"
      }
    }
  }
}
~~~

The supplied http and https launch profiles run in the Debug environment on ports 5083 and 7121. OpenAPI is mapped only when ASPNETCORE_ENVIRONMENT is Development; the project does not configure Swagger UI.

~~~bash
dotnet restore
dotnet build
dotnet run --launch-profile http
~~~

The project targets x86 and copies the required native reader libraries from libs/ during build. Run it in a compatible Windows environment.

## Authentication

Every API endpoint requires an Authorization: Bearer token containing the default-roles-service role in Keycloak's realm_access.roles claim. The configured token issuer and audience must match IamConfig.

The API validates issuer, audience, token lifetime, and signing key. It maps realm_access.roles to framework role claims and allows five minutes of clock skew.

Acquire a token with the OAuth 2.0 client-credentials flow:

~~~http
POST https://<issuer>/protocol/openid-connect/token
Content-Type: application/x-www-form-urlencoded

grant_type=client_credentials&client_id=<client-id>&client_secret=<client-secret>
~~~

## Interactive console

The console is served at /. It includes reader operations, production and warehouse workflows, and sample-barcode management. After entering a bearer token, the database view refreshes every five seconds. Clearing the token clears the displayed records.

## Response format

JSON responses use snake_case fields and a common envelope:

~~~json
{
  "success": true,
  "status_code": 200,
  "message": "OK",
  "timestamp": "<UTC timestamp>",
  "data": {}
}
~~~

Errors replace data with error.message. Missing required query parameters use the same envelope. Successful DELETE requests return 204 No Content without a body. Status codes and envelope messages reflect the HTTP result.

## RFID endpoints

Base route: /api/uhf. Except where noted, requests use query parameters and require a connectionId from connect.

| Method and route | Inputs | Behavior |
|---|---|---|
| GET /connect | ip, port | Connect to a reader; returns device_address and connection_id. |
| GET /disconnect | connectionId | Close and remove the active session. |
| POST /power | connectionId, power, optional save | Set reader power; API range is 0–255, reader support varies, and the console limits input to 0–30. save defaults to false. |
| GET /power | connectionId | Read current reader power in dBm. |
| GET /antenna | connectionId | Read enabled antenna numbers (1–16). The result is an array of enabled antenna numbers. |
| POST /antenna | connectionId, optional repeated antennas, optional save | Set the enabled antenna numbers; the set replaces the existing selection. Omit antennas to disable all; otherwise provide unique values from 1 to 16. save defaults to false. |

| GET /inventory | connectionId | Scan for 500 ms; returns unique EPC/TID pairs. |
| POST /write | connectionId, epcCode | Write a 24-character hexadecimal EPC. Input spaces are stripped; the response uses compact epc. |
| POST /mask | connectionId, bank, startAddress, data | Set a per-session memory-bank match. |
| POST /unmask | connectionId, optional bank | Clear the selected bank's match; bank defaults to 1. |
| POST /designate | connectionId, epcCode | Select a complete 24-character EPC. |
| POST /production-scan | connectionId, barcode | Write a blank tag using its database barcode record. |
| POST /warehouse-stock-in | connectionId | Mark a produced tag as received into inventory. |
| POST /warehouse-stock-out | connectionId | Mark a stocked tag as dispatched. |

All reader operations are under the same authenticated controller. For full response examples and errors, use the API guide.

### Tag selection and write behavior

- Memory banks are 1 = EPC, 2 = TID, and 3 = USER. EPC data starts at byte offset 4; TID and USER start at 0.
- Mask data is hexadecimal bytes; spaces are ignored. Short values match prefixes. Setting a mask replaces the previous mask or designation for that connection.
- Inventory applies an active mask after scanning. Write passes the active selector to the reader; a selector can match multiple tags, and the reader chooses which matching tag responds.
- Designate accepts a 24-character EPC (spaces are stripped) and is equivalent to a complete EPC mask at bank 1, offset 4. Use unmask with bank 1 to clear it.
- Masks are held in server memory. They do not modify tag memory or persist on the reader.
- Inventory scans for 500 ms and returns EPC/TID pairs with ant, rssi, pc, user, and sensor fields; pc, user, or sensor may be empty if the reader omits them.

### Production and warehouse workflows

| Operation | Preconditions and updates |
|---|---|
| Production scan | Requires a blank EPC and a matching barcode record not already marked produced. Writes rfid_code + dem_mk and sets prod_mk to Y. |
| Stock-in | Finds the record by the tag's 20-character rfid_code; rejects prod_mk = N or inout_mk = A. Writes the 1111 suffix and sets dem_mk to 1111 and inout_mk to A. |
| Stock-out | Requires nonempty inout_mk and rejects prod_mk = N or inout_mk = B. Writes the 0000 suffix and sets dem_mk to 0000 and inout_mk to B. |

When a workflow's database update fails after writing the tag, the controller attempts to restore the prior EPC. A failed rollback returns a gateway error.

## Sample-barcode database

The entity maps to PostgreSQL table sample_barcode. This repository has no schema script or EF Core migrations.

| Column | Required | Meaning |
|---|---:|---|
| id | Yes | Integer primary key |
| barcode | Yes | Production-scan lookup value |
| rfid_code | Yes | First 20 hexadecimal characters of an EPC |
| dem_mk | Yes | Four-character EPC suffix |
| prod_mk | Yes | Production status; Y means produced, N means not produced |
| inout_mk | No | Warehouse status; A = stocked in, B = stocked out |

The application looks up a single row by barcode or rfid_code, so those values should be unique. The entity does not configure unique indexes, maximum lengths, or migrations; define constraints appropriate to the deployment.

Example starter schema (add uniqueness constraints if appropriate for your data):

~~~sql
CREATE TABLE sample_barcode (
    id integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    barcode text NOT NULL,
    rfid_code text NOT NULL,
    dem_mk text NOT NULL,
    prod_mk text NOT NULL,
    inout_mk text NULL
);
~~~

If importing explicit IDs into a table that uses a PostgreSQL serial column, synchronize its sequence with the largest ID to avoid a collision on the next insert.

The console validates rfid_code as 20 hexadecimal characters, dem_mk as four binary digits, prod_mk as Y or N, and inout_mk as empty, A, or B. Creating records is limited to two rows.

| Method and route | Result |
|---|---|
| GET /sample-barcode | List records ordered by id |
| POST /sample-barcode | Create a record; returns 409 when the two-record limit is reached |
| PUT /sample-barcode/{id} | Update a record |
| DELETE /sample-barcode/{id} | Delete a record; returns 204 without a body |

These routes share the /api/uhf base path and bearer-token authorization. Create and update accept JSON request bodies; reader and workflow endpoints use query parameters.

## Connections and concurrency

Connections are stored in process memory and identified by GUID connection_id values. The manager rejects a second tracked session for the same client IP or reader address (ip:port). Sessions end on disconnect or process stop and are not shared across application instances.

The client/device checks occur before adding a session and are not a distributed atomic lock. Simultaneous requests or multiple application instances can bypass them.

## Project layout

~~~text
Configurations/   EF Core context and PostgreSQL setup
Constants/        Response and connection messages
Controllers/      RFID and sample-barcode endpoints
Helpers/          Data conversion, validation, native reader wrapper
libs/             32-bit reader and runtime DLLs
Managers/         In-memory connection tracking
Models/           API responses, tag and database entities
Services/         Reader operations and workflow logic
wwwroot/          Interactive web console
Program.cs        Startup, dependency injection, authentication
RFIDAPI.csproj    Target framework, packages, native DLL copy rules
~~~

