# HTTP contract and hosting checks

Use Windows with the .NET Framework 4.8.1 targeting pack and runtime, the .NET
SDK and the ASP.NET Core 9 shared framework. The last command also needs the
.NET 10 targeting pack and ASP.NET Core 10 runtime. Run each command from the
repository root. The hosting project builds the Framework client executable
itself. No application needs to be launched manually.

```powershell
& .\runtime_tests\Http\Hosting\Test-FrameworkReference.ps1
dotnet test tests/NekoLib.Http.Tests/Unit -c Release --blame-hang-timeout 18s
dotnet test tests/NekoLib.Http.Tests/Contracts -c Release --blame-hang-timeout 18s
dotnet test runtime_tests/Http/Streaming -c Release --blame-hang-timeout 18s
dotnet test runtime_tests/Http/Hosting -c Release --blame-hang-timeout 20s
dotnet test runtime_tests/Http/Hosting -c Release -p:HttpHostingTestFramework=net10.0 --blame-hang-timeout 20s
```

The reference probe uses installed packs and an isolated local restore source.
The test projects use the same xUnit and test SDK versions as the HTTP unit
suite. Their normal restore needs the dependencies available. Tests use
synthetic data and ephemeral IPv4 loopback listeners with proxy and redirects
disabled. No external provider is contacted.

## Local qualification

The Release run on Windows used SDK 11.0.101, .NET Framework 4.8.1,
ASP.NET Core 9.0.23 and ASP.NET Core 10.0.16. NuGet auditing was disabled
for local restore. These results cover the project references in this branch.

| Check | Result |
|---|---|
| Shared framework reference | Expected NETSDK1073 on net481 and successful compilation on net9.0 |
| Existing client and streaming unit suite | 45 passed on each of net481 and net9.0, including 29 existing tests |
| Contract unit suite | 17 passed on each client target |
| Scripted HTTP/1.1 socket checks | 6 passed on each client target |
| Hosting suite with net9.0 application | 9 passed, including the net481 client process |
| Hosting suite with net10.0 application | 9 passed, including the net481 client process |

The host supplies the assigned port to the child process. The executable only
builds a numeric loopback URI. The same client code also runs in process. Both
use the shared GET and POST declarations, call an ordinary route, read the first
event while the publisher waits and cancel a pending second read. The test
requires the publisher to observe the disconnect before the host shuts down.

The remaining cases cover malformed and duplicate input, byte limits,
authorization, virtual host rejection, frame validation, host isolation,
admission and teardown, plus a consumer-owned WebApplication with a native
authorization policy on a route group. The .NET 10 run loads the same net9.0
library assets in a newer application. Neither run hosts ASP.NET Core inside
.NET Framework. These tests do not qualify public deployment, TLS, an external
provider, release packages or approved API manifests.

See [the hosting reference](../../../docs/modules/Http/HOSTING.md) for the
supported shapes and integration examples.
