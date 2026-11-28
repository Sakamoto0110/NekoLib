# NekoLib.Devices for {{target}}

**Kind:** guide

**Lifecycle:** current

**Subject:** getting-started article that DocFX renders for each NekoLib.Devices target in the HTML reference

NekoLib.Devices drives a device that speaks over a byte stream, such as a serial controller, a locker board, a scale, or an endpoint reachable over TCP or a named pipe. It has no NekoLib project dependency. Diagnostics arrive through one plain delegate that the application bridges to its own logger.

A transport owns the connection and the bytes. A protocol owns framing and reply interpretation. [HardwareEngine](xref:NekoLib.Devices.Core.Engine.HardwareEngine) runs one serialized transaction across the two.

## Send one command over a serial port

```csharp
var protocol = new ProtocolRaw(new SerialConfig
{
    PortName = "COM3",
    BaudRate = 9600,
    DataBits = 8,
    StopBits = System.IO.Ports.StopBits.One
});
using var transport = new SerialCommTransport();
var engine    = new HardwareEngine(transport, protocol);

var response = await engine.SendAsync(
    new HardwareOperation { Operation = "ping", Args = { ["RawText"] = "PING\r\n" } },
    timeout: 2000);
```

The application owns the transport's lifetime. [ICommTransport](xref:NekoLib.Devices.Core.Transport.ICommTransport) is not `IDisposable`, and the engine never disposes the transport it receives. A timed-out operation leaves the receive state indeterminate: by default a late reply can satisfy the next operation. Strict request/response protocols opt into `CloseTransportOnNoResponse` or carry their own correlation.

## Read next

- [Devices technical reference](../../../modules/Devices/REFERENCE.md)
- [HardwareEngine](xref:NekoLib.Devices.Core.Engine.HardwareEngine)
- [IHardwareProtocol](xref:NekoLib.Devices.Core.Abstractions.IHardwareProtocol) for framed protocols
- [SerialCommTransport](xref:NekoLib.Devices.Core.Transport.SerialCommTransport), [TcpCommTransport](xref:NekoLib.Devices.Core.Transport.TcpCommTransport) and [NamedPipeCommTransport](xref:NekoLib.Devices.Core.Transport.NamedPipeCommTransport)
