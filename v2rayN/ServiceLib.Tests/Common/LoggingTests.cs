using NLog;
using NLog.Targets;
using ServiceLib.Common;

namespace ServiceLib.Tests.Common;

[NotInParallel]
public class LoggingTests
{
    [Test]
    public async Task SetupLimitsFileSizeAndArchiveCount()
    {
        var previousConfiguration = LogManager.Configuration;
        try
        {
            Logging.Setup();

            var fileTarget = LogManager.Configuration!.AllTargets.OfType<FileTarget>().Single();
            await fileTarget.ArchiveAboveSize.Should().BeEqualTo(20L * 1024 * 1024);
            await fileTarget.MaxArchiveFiles.Should().BeEqualTo(100);
        }
        finally
        {
            LogManager.Configuration = previousConfiguration;
        }
    }
}
