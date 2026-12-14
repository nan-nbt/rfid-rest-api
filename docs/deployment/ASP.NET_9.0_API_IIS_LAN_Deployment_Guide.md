ASP.NET 9.0 API — IIS LAN Deployment
Guide

Complete technical specification and step-by-step guide for Windows 11 and Windows Server IIS

hosting with RFID hardware and native DLL support.

Deployment Summary

Setting / Property

Configuration Value

API Project Name

RFIDAPI ASP.NET 9.0

Web Server

IIS Internet Information Services) as Reverse Proxy

Deployment Directory

C:\inetpub\wwwroot\rfidapi

Application Pool

RfidApiPool No Managed Code, AlwaysRunning)

Network Binding Port

5083

Firewall Rule

Inbound TCP Port 5083 Allowed

Target OS

Windows Server 2016 & Windows 10/11 Pro/Enterprise

Step 1 Enable IIS Web Server Features

Open PowerShell as Administrator and execute the following command to enable the required IIS

features:

Shell

Enable-WindowsOptionalFeature -Online -FeatureName IIS-WebServerRole,

IIS-WebServer, IIS-ManagementConsole, IIS-ApplicationDevelopment,

IIS-NetFxExtensibility45, IIS-ASP, IIS-ASPNET45 -All

Step 2 Install .NET 9 Hosting Bundle

1.  Download and install the official .NET 9.0 Hosting Bundle installer from Microsoft.

2.  Restart IIS services to register the ASP.NET Core Module ANCM v2

Shell

net stop was /y

net start w3svc

Step 3 Publish the Project

Navigate to your project root folder in PowerShell and build/publish the release files directly to the

IIS root directory:

Shell

dotnet publish RFIDAPI.csproj -c Release -o C:\inetpub\wwwroot\rfidapi

Architecture Note: If your RFID SDK uses a 32-bit native DLL (e.g., RFIDAPI.dll), ensure the

project file (.csproj) targets x86/AnyCPU, or publish specifying the target architecture:

Shell

dotnet publish RFIDAPI.csproj -c Release -r win-x86 --self-contained false -o

C:\inetpub\wwwroot\rfidapi

Step 4 Configure IIS Application Pool & Website

1. Application Pool Setup

●  Open IIS Manager (inetmgr).

●  Right-click Application Pools → Add Application Pool...

●  Name: RfidApiPool

●

.NET CLR Version: No Managed Code

●  Managed Pipeline Mode: Integrated

●  Right-click RfidApiPool → Advanced Settings...

○  Start Mode: AlwaysRunning

○  Enable 32Bit Applications: Set to True if using 32-bit (x86) RFID DLLs/SDKs, or

False if using 64-bit (x64).

2. Website Setup

●  Right-click Sites → Add Website...

●  Site name: RFID API

●  Application pool: RfidApiPool

●  Physical path: C:\inetpub\wwwroot\rfidapi

●  Binding: Type http, Port 5083, Host Name: Leave blank)

Step 5 Set Folder Permissions, Hardware Access & Firewall
Rules

Run these administrative commands in PowerShell to grant directory permissions, set up firewall

access, and allow hardware/COM port communication:

Shell

# Grant IIS AppPool read/execute/write rights to physical folder

icacls "C:\inetpub\wwwroot\rfidapi" /grant "IIS_IUSRS:(OI)(CI)F" /T

# Open Windows Firewall Port 5083 for LAN clients

New-NetFirewallRule -DisplayName "LAN API (Port 5083)" -Direction Inbound

-LocalPort 5083 -Protocol TCP -Action Allow

Hardware Access Note COM / Serial / USB Ports)

IIS runs under an isolated background service account (AppPoolIdentity). If your RFID API

connects to local hardware via USB or Serial COM ports:

1.  Open IIS Manager → Application Pools → RfidApiPool → Advanced Settings.

2.  Under Process Model → Identity, if AppPoolIdentity lacks permission to open COM

ports or hardware drivers, change Identity to LocalSystem or NetworkService.

Step 6 Updating Project Code in the Future

Whenever code updates are made, run this automated PowerShell script to safely stop the

AppPool, publish new binaries, and restart the service:

Shell

Stop-WebAppPool -Name "RfidApiPool"

dotnet publish RFIDAPI.csproj -c Release -o C:\inetpub\wwwroot\rfidapi

Start-WebAppPool -Name "RfidApiPool"

System Reboot Note

IIS runs as a native Windows Service (W3SVC) configured to Automatic startup. Your ASP.NET 9.0

API will resume serving network requests automatically upon Windows system boot without

requiring user login.

