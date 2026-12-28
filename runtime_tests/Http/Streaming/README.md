# HTTP streaming loopback checks

**Kind:** guide

**Lifecycle:** current

**Subject:** Incremental response and upload checks against a local HTTP peer

From the repository root on Windows with .NET Framework 4.8.1 and .NET 9 installed, run

```powershell
dotnet test runtime_tests/Http/Streaming -c Release --blame-hang-timeout 18s
```

The test peer binds IPv4 loopback port zero. Proxy use and redirects are
disabled. The peer keeps a chunked response open, verifies that the first
block or CR-delimited event arrives before EOF, then waits for socket closure
after cancellation of a pending read or of the opening token. Two upload cases
gate a non-seekable producer after seven bytes. The peer must see the prefix
before the test releases the source or cancels it. Each exchange has a deadline.

These are synthetic HTTP/1.1 checks. They use no external provider, credentials,
TLS, or application host. Run the deterministic suite separately with
`dotnet test tests/NekoLib.Http.Tests/Unit -c Release`. The
[hosting checks](../Hosting/README.md#local-qualification) cover HTTP/2
uploads against Kestrel.
