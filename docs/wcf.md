# WCF for older apps

Apps for .NET Framework talk to other programs through WCF (`System.ServiceModel`). In .NET only the client of it is left. Here there are both.

| Part | From where |
|---|---|
| Client: `ClientBase`, `ChannelFactory`, bindings, contracts | Microsoft packages `System.ServiceModel.*` 10.1.0 (MIT) |
| Server: `ServiceHost`, `ServiceBehaviorAttribute`, `IServiceBehavior`, `ServiceDebugBehavior`, `ChannelDispatchers` | Our own, [src/Compat/System.ServiceModel](../src/Compat/System.ServiceModel) |

An app sees one assembly `System.ServiceModel` from the folder `compat`: it forwards 472 types to the packages, the rest are declared in it. Each app has its own copy, because WCF builds classes from the contracts of the app as it runs, and would mix up two apps with the same names.

## What the server can do

| | |
|---|---|
| Pipes (`NetNamedPipeBinding`) | Yes. On Windows any WCF client finds the service by its address. On Linux the pipe is open to programs of the same user, but there are no clients for it |
| TCP (`NetTcpBinding`) | Yes, with a session and without. One port can have several services |
| HTTP (`BasicHttpBinding`, `WSHttpBinding`) | Yes, without HTTPS |
| Security | None, or by the Windows user. No certificates |
| Service object | One for all, per session or per call. One call at a time or many at once |
| Operations | Plain, `async`, `Begin`/`End`, one-way, with `out` and `ref` |
| Errors | `FaultException<T>`, `IErrorHandler`, error text if wanted |

Missing: callbacks (`CallbackContract`), message contracts, `XmlSerializerFormat`, transactions, the service description (WSDL), settings from `app.config`. About the first three, `Open` says so plainly.

A service on `localhost` listens only to this computer. In .NET Framework it listened to all of its addresses.

## How it is checked

The check is built for .NET Framework. Its answers on the real .NET Framework 4.8 are written into the tests as a sample. The tests compare three pairs with it: our server with our client, the real client with our server, and our client with the real server. The answers match word for word, including the kinds of errors and when a session breaks. There is one difference: if no one is at an HTTP address, the Microsoft client for .NET throws `CommunicationException`, while the old one threw `EndpointNotFoundException`.

Tests: [OldServiceTests.cs](../tests/SixSeven.Host.Tests/OldServiceTests.cs), the check itself: [Service.cs](../tests/OldApp/Service.cs). The half with .NET Framework runs only on Windows.
