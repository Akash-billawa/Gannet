using Xunit;

namespace Gannet.Core.Tests;

// The outbox store path is a process-global (CompletionOutbox.PathOverride).
// Tests that redirect it must never run concurrently with each other or with
// other outbox test classes, so all of them share this collection.
[CollectionDefinition("CompletionOutbox", DisableParallelization = true)]
public sealed class CompletionOutboxCollection
{
}
