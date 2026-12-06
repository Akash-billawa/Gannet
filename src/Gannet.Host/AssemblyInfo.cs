using System.Runtime.Versioning;

// Gannet.Host is a Windows native-messaging host: it uses named pipes with
// native current-user DACLs, so the whole assembly is Windows-only.
[assembly: SupportedOSPlatform("windows")]
