using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Gannet.Installer.Tests
{
    public sealed class LegacyCleanupTests
    {
        [Fact]
        public void BuildPlan_NormalCase_IsAllowed()
        {
            const string newRoot = @"C:\Programs\Gannet";
            var plan = LegacyCleanup.BuildPlan(
                newRoot,
                fileExists: p => p == LegacyCleanup.LegacyShellExe,
                dirExists: _ => true,
                isReparsePoint: _ => false);

            Assert.True(plan.ShouldRun);
            Assert.Empty(plan.Reasons);
            Assert.Equal(LegacyCleanup.LegacyInstallRoot, plan.LegacyRoot);
            Assert.Equal(LegacyCleanup.LegacyShellExe, plan.LegacyShellExe);
            Assert.Equal(newRoot, plan.NewInstallRoot);
            Assert.Equal(LegacyCleanup.LegacyRunValueName, plan.RunValueName);
            Assert.Equal(LegacyCleanup.LegacyUninstallKeyName, plan.UninstallKeyName);
            Assert.Equal(LegacyCleanup.LegacyStartMenuDir, plan.StartMenuDir);
            Assert.Equal(LegacyCleanup.LegacyDesktopLnk, plan.DesktopLnk);
        }

        [Fact]
        public void BuildPlan_MissingLegacyExe_Refuses()
        {
            var plan = LegacyCleanup.BuildPlan(
                @"C:\Programs\Gannet",
                fileExists: _ => false,
                dirExists: _ => true,
                isReparsePoint: _ => false);

            Assert.False(plan.ShouldRun);
            Assert.NotEmpty(plan.Reasons);
        }

        [Fact]
        public void BuildPlan_NullOrWhitespaceNewRoot_Refuses()
        {
            var planNull = LegacyCleanup.BuildPlan(
                null,
                fileExists: p => p == LegacyCleanup.LegacyShellExe,
                dirExists: _ => true,
                isReparsePoint: _ => false);
            var planBlank = LegacyCleanup.BuildPlan(
                "   ",
                fileExists: p => p == LegacyCleanup.LegacyShellExe,
                dirExists: _ => true,
                isReparsePoint: _ => false);

            Assert.False(planNull.ShouldRun);
            Assert.NotEmpty(planNull.Reasons);
            Assert.False(planBlank.ShouldRun);
            Assert.NotEmpty(planBlank.Reasons);
        }

        [Fact]
        public void BuildPlan_NewRootEqualsLegacyRoot_Refuses()
        {
            var plan = LegacyCleanup.BuildPlan(
                LegacyCleanup.LegacyInstallRoot + Path.DirectorySeparatorChar,
                fileExists: p => p == LegacyCleanup.LegacyShellExe,
                dirExists: _ => true,
                isReparsePoint: _ => false);

            Assert.False(plan.ShouldRun);
            Assert.NotEmpty(plan.Reasons);
        }

        [Fact]
        public void BuildPlan_NewRootNestedUnderLegacyRoot_Refuses()
        {
            var nested = Path.Combine(LegacyCleanup.LegacyInstallRoot, "Gannet");
            var plan = LegacyCleanup.BuildPlan(
                nested,
                fileExists: p => p == LegacyCleanup.LegacyShellExe,
                dirExists: _ => true,
                isReparsePoint: _ => false);

            Assert.False(plan.ShouldRun);
            Assert.NotEmpty(plan.Reasons);
        }

        [Fact]
        public void BuildPlan_LegacyRootNestedUnderNewRoot_Refuses()
        {
            var parent = Path.GetDirectoryName(LegacyCleanup.LegacyInstallRoot);
            var plan = LegacyCleanup.BuildPlan(
                parent,
                fileExists: p => p == LegacyCleanup.LegacyShellExe,
                dirExists: _ => true,
                isReparsePoint: _ => false);

            Assert.False(plan.ShouldRun);
            Assert.NotEmpty(plan.Reasons);
        }

        [Fact]
        public void BuildPlan_ReparseLegacyRoot_Refuses()
        {
            var plan = LegacyCleanup.BuildPlan(
                @"C:\Programs\Gannet",
                fileExists: p => p == LegacyCleanup.LegacyShellExe,
                dirExists: _ => true,
                isReparsePoint: p => string.Equals(p, LegacyCleanup.LegacyInstallRoot, StringComparison.OrdinalIgnoreCase));

            Assert.False(plan.ShouldRun);
            Assert.NotEmpty(plan.Reasons);
        }

        [Fact]
        public void BuildPlan_ReparseNewRoot_Refuses()
        {
            const string newRoot = @"C:\Programs\Gannet";
            var plan = LegacyCleanup.BuildPlan(
                newRoot,
                fileExists: p => p == LegacyCleanup.LegacyShellExe,
                dirExists: _ => true,
                isReparsePoint: p => string.Equals(p, newRoot, StringComparison.OrdinalIgnoreCase));

            Assert.False(plan.ShouldRun);
            Assert.NotEmpty(plan.Reasons);
        }

        [Fact]
        public void BuildPlan_NeverTargetsGannet()
        {
            var plan = LegacyCleanup.BuildPlan(
                InstallerOps.InstallRoot,
                fileExists: p => p == LegacyCleanup.LegacyShellExe,
                dirExists: _ => false,
                isReparsePoint: _ => false);

            Assert.True(plan.ShouldRun);
            Assert.Equal("ReaDM", plan.RunValueName);
            Assert.NotEqual("Gannet", plan.RunValueName, StringComparer.OrdinalIgnoreCase);
            Assert.EndsWith(@"\ReaDM", plan.UninstallKeyName, StringComparison.OrdinalIgnoreCase);
            Assert.False(plan.UninstallKeyName.EndsWith(@"\Gannet", StringComparison.OrdinalIgnoreCase));
            Assert.EndsWith(@"\ReaDM", plan.StartMenuDir, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("ReaDM.lnk", Path.GetFileName(plan.DesktopLnk));

            var plannedTargets = new[]
            {
                plan.LegacyRoot,
                plan.LegacyShellExe,
                plan.RunValueName,
                plan.UninstallKeyName,
                plan.StartMenuDir,
                plan.DesktopLnk,
                Path.GetFileName(plan.DesktopLnk)
            };

            var forbidden = new[]
            {
                InstallerOps.InstallRoot,
                InstallerOps.RunValueName,
                InstallerOps.UninstallKeyName,
                "Gannet.lnk"
            };

            foreach (var target in plannedTargets)
            {
                foreach (var gannet in forbidden)
                {
                    Assert.False(
                        string.Equals(target, gannet, StringComparison.OrdinalIgnoreCase),
                        $"Planned target '{target}' must never equal '{gannet}'.");
                }
            }
        }

        [Fact]
        public void Apply_WhenPlanRefused_DoesNothingButLog()
        {
            var plan = LegacyCleanup.BuildPlan(
                @"C:\Programs\Gannet",
                fileExists: _ => false,
                dirExists: _ => false,
                isReparsePoint: _ => false);

            Assert.False(plan.ShouldRun);

            var log = new List<string>();
            LegacyCleanup.Apply(plan, log);

            Assert.NotEmpty(log);
            Assert.Contains(log, line => line.Contains(plan.Reasons[0], StringComparison.Ordinal));
            Assert.DoesNotContain(log, line => line.Contains("legacy-cleanup: start", StringComparison.OrdinalIgnoreCase));
        }
    }
}
