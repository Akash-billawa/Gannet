using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Gannet.Shell.Tests
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    [XunitTestCaseDiscoverer("Gannet.Shell.Tests.SkippableFactDiscoverer", "Gannet.Shell.Tests")]
    public sealed class SkippableFactAttribute : FactAttribute
    {
    }

    public sealed class SkippableFactDiscoverer : IXunitTestCaseDiscoverer
    {
        private readonly IMessageSink diagnosticMessageSink;

        public SkippableFactDiscoverer(IMessageSink diagnosticMessageSink)
        {
            this.diagnosticMessageSink = diagnosticMessageSink;
        }

        public IEnumerable<IXunitTestCase> Discover(ITestFrameworkDiscoveryOptions discoveryOptions, ITestMethod testMethod, IAttributeInfo factAttribute)
        {
            yield return new SkippableTestCase(
                diagnosticMessageSink,
                discoveryOptions.MethodDisplayOrDefault(),
                discoveryOptions.MethodDisplayOptionsOrDefault(),
                testMethod);
        }
    }

    public sealed class SkippableTestCase : XunitTestCase
    {
        [Obsolete("Called by the de-serializer; should only be called by deriving classes for de-serialization purposes")]
        public SkippableTestCase()
        {
        }

        public SkippableTestCase(
            IMessageSink diagnosticMessageSink,
            TestMethodDisplay defaultMethodDisplay,
            TestMethodDisplayOptions defaultMethodDisplayOptions,
            ITestMethod testMethod,
            object[]? testMethodArguments = null)
            : base(diagnosticMessageSink, defaultMethodDisplay, defaultMethodDisplayOptions, testMethod, testMethodArguments)
        {
        }

        public override async Task<RunSummary> RunAsync(
            IMessageSink diagnosticMessageSink,
            IMessageBus messageBus,
            object[] constructorArguments,
            ExceptionAggregator aggregator,
            CancellationTokenSource cancellationTokenSource)
        {
            var bus = new SkipConvertingMessageBus(messageBus);
            var summary = await base.RunAsync(diagnosticMessageSink, bus, constructorArguments, aggregator, cancellationTokenSource);
            summary.Failed -= bus.ConvertedCount;
            summary.Skipped += bus.ConvertedCount;
            return summary;
        }

        private sealed class SkipConvertingMessageBus : IMessageBus
        {
            private readonly IMessageBus nextBus;

            public SkipConvertingMessageBus(IMessageBus nextBus)
            {
                this.nextBus = nextBus;
            }

            public int ConvertedCount { get; private set; }

            public bool QueueMessage(IMessageSinkMessage message)
            {
                if (message is ITestFailed failed
                    && failed.ExceptionTypes != null
                    && failed.ExceptionTypes.Length > 0
                    && failed.ExceptionTypes[0] == typeof(SkipException).FullName)
                {
                    ConvertedCount++;
                    var reason = failed.Messages != null && failed.Messages.Length > 0 ? failed.Messages[0] : "Skipped";
                    return nextBus.QueueMessage(new TestSkipped(failed.Test, reason));
                }
                return nextBus.QueueMessage(message);
            }

            public void Dispose()
            {
                nextBus.Dispose();
            }
        }
    }
}
