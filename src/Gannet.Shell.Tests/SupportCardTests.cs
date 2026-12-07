using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using Gannet.Shell.Services;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class SupportCardTests
{
    private sealed class FakeUrlLauncher : IUrlLauncher
    {
        private readonly bool _result;
        public List<string> OpenedUrls { get; } = new();

        public FakeUrlLauncher(bool result = true)
        {
            _result = result;
        }

        public bool Open(string url)
        {
            OpenedUrls.Add(url);
            return _result;
        }
    }

    [Fact]
    public void SupportUrls_ConstantsAreExact()
    {
        Assert.Equal("https://buymeacoffee.com/akash_billawa", SupportUrls.BuyMeACoffee);
        Assert.Equal("https://github.com/Akash-billawa/Gannet", SupportUrls.GitHubRepo);
    }

    [Fact]
    public void SupportCard_ConstructionPerformsNoLaunch()
    {
        RunSta(() =>
        {
            var fake = new FakeUrlLauncher(result: true);
            var card = new SupportCard(fake);

            Assert.NotNull(card);
            Assert.Empty(fake.OpenedUrls);
            Assert.Equal(Visibility.Collapsed, card.OpenFailedText.Visibility);
        });
    }

    [Fact]
    public void SupportButton_OpensBuyMeACoffeeExactlyOnce()
    {
        RunSta(() =>
        {
            var fake = new FakeUrlLauncher(result: true);
            var card = new SupportCard(fake);
            card.Measure(new Size(560, 400));
            card.Arrange(new Rect(0, 0, 560, 400));
            card.UpdateLayout();

            card.SimulateSupportClick();

            var launched = Assert.Single(fake.OpenedUrls);
            Assert.Equal(SupportUrls.BuyMeACoffee, launched);
            Assert.Equal(Visibility.Collapsed, card.OpenFailedText.Visibility);
        });
    }

    [Fact]
    public void SupportButton_LaunchFailure_CopiesUrlAndShowsMessage()
    {
        RunSta(() =>
        {
            var fake = new FakeUrlLauncher(result: false);
            var card = new SupportCard(fake);

            card.SimulateSupportClick();

            var launched = Assert.Single(fake.OpenedUrls);
            Assert.Equal(SupportUrls.BuyMeACoffee, launched);
            Assert.Equal(SupportUrls.BuyMeACoffee, Clipboard.GetText());
            Assert.Equal(Visibility.Visible, card.OpenFailedText.Visibility);
        });
    }

    [Fact]
    public void GitHubLink_OpensRepoExactlyOnce()
    {
        RunSta(() =>
        {
            var fake = new FakeUrlLauncher(result: true);
            var card = new SupportCard(fake);

            card.SimulateGitHubClick();

            var launched = Assert.Single(fake.OpenedUrls);
            Assert.Equal(SupportUrls.GitHubRepo, launched);
            Assert.Equal(Visibility.Collapsed, card.OpenFailedText.Visibility);
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "STA test timed out");
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
