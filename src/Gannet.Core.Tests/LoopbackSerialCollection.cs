using Xunit;

namespace Gannet.Core.Tests;

/// <summary>Loopback/process-heavy tests that are timing-sensitive under full-suite parallel
/// load on shared CI runners. Tests in this collection do not run in parallel with any
/// other test collection.</summary>
[CollectionDefinition("LoopbackSerial", DisableParallelization = true)]
public sealed class LoopbackSerialCollectionDefinition
{
}
