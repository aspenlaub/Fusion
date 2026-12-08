using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aspenlaub.Net.GitHub.CSharp.Fusion.Interfaces;
using Aspenlaub.Net.GitHub.CSharp.Gitty;
using Aspenlaub.Net.GitHub.CSharp.Gitty.Extensions;
using Aspenlaub.Net.GitHub.CSharp.Gitty.Interfaces;
using Aspenlaub.Net.GitHub.CSharp.Gitty.TestUtilities;
using Aspenlaub.Net.GitHub.CSharp.Gitty.TestUtilities.Aspenlaub.Net.GitHub.CSharp.Gitty.TestUtilities;
using Aspenlaub.Net.GitHub.CSharp.Nuclide.Interfaces;
using Aspenlaub.Net.GitHub.CSharp.Pegh.Entities;
using Aspenlaub.Net.GitHub.CSharp.Pegh.Extensions;
using Aspenlaub.Net.GitHub.CSharp.Pegh.Interfaces;
using Aspenlaub.Net.GitHub.CSharp.Skladasu.Entities;
using Aspenlaub.Net.GitHub.CSharp.Skladasu.Interfaces;
using Autofac;
using LibGit2Sharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]
namespace Aspenlaub.Net.GitHub.CSharp.Fusion.Test;

[TestClass]
public class NugetPackageUpdaterTest {
    private static readonly TestTargetFolder _pakledConsumerTarget
        = new(nameof(NugetPackageUpdaterTest), "PakledConsumer");
    private const string _pakledConsumerHeadTipSha = "ef319b5641a7a6f4dc59e47e8294bfdd2d48e465"; // Before Pakled update
    private const string _pakledVersion = "2.4.2620.948"; // Before Pakled update

    private static readonly TestTargetFolder _dotNetEfToyTarget
        = new(nameof(NugetPackageUpdaterTest), "DotNetEfToy");
    private const string _dotNetEfToyHeadTipSha = "6af3165cd768af3a04ca82350a09b62939e407ff"; // At the crossroads

    private static IContainer _container;

    [ClassInitialize]
    public static void ClassInitialize(TestContext context) {
        _container = new ContainerBuilder().UseGittyTestUtilities().UseFusionNuclideProtchAndGitty("Fusion").Build();
    }

    [TestInitialize]
    public void Initialize() {
        _pakledConsumerTarget.Delete();
        IGitUtilities gitUtilities = _container.Resolve<IGitUtilities>();
        string url = "https://github.com/aspenlaub/" + _pakledConsumerTarget.SolutionId + ".git";
        var errorsAndInfos = new ErrorsAndInfos();
        gitUtilities.Clone(url, "master", _pakledConsumerTarget.Folder(), new CloneOptions { BranchName = "master" }, true, errorsAndInfos);
        Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
        _dotNetEfToyTarget.Delete();
        url = "https://github.com/aspenlaub/" + _dotNetEfToyTarget.SolutionId + ".git";
        gitUtilities.Clone(url, "master", _dotNetEfToyTarget.Folder(), new CloneOptions { BranchName = "master" }, true, errorsAndInfos);
        Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
    }

    [TestCleanup]
    public void TestCleanup() {
        _pakledConsumerTarget.Delete();
        _dotNetEfToyTarget.Delete();
    }

    [TestMethod]
    public async Task CanIdentifyNugetPackageOpportunity() {
        ISimpleLogger simpleLogger = _container.Resolve<ISimpleLogger>();
        using (simpleLogger.BeginScope(SimpleLoggingScopeId.Create(nameof(CanIdentifyNugetPackageOpportunity)))) {
            IGitUtilities gitUtilities = _container.Resolve<IGitUtilities>();
            var errorsAndInfos = new ErrorsAndInfos();
            gitUtilities.Reset(_pakledConsumerTarget.Folder(), _pakledConsumerHeadTipSha, errorsAndInfos);
            Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
            bool yesNo = await NugetUpdateOpportunitiesAsync(_pakledConsumerTarget, errorsAndInfos);
            Assert.IsTrue(yesNo);
            Assert.Contains(i => i.Contains($"package Pakled from {_pakledVersion}"), errorsAndInfos.Infos);
            IPackageUpdateOpportunity packageUpdateOpportunity = await EntityFrameworkNugetUpdateOpportunitiesAsync(_pakledConsumerTarget,
                false, errorsAndInfos);
            Assert.IsFalse(packageUpdateOpportunity.YesNo);
            Assert.IsTrue(string.IsNullOrEmpty(packageUpdateOpportunity.PotentialMigrationId));
        }
    }

    [TestMethod]
    public async Task CannotGoAcrossMajorEntityFrameworkVersions() {
        ISimpleLogger simpleLogger = _container.Resolve<ISimpleLogger>();
        using (simpleLogger.BeginScope(SimpleLoggingScopeId.Create(nameof(CannotGoAcrossMajorEntityFrameworkVersions)))) {
            IGitUtilities gitUtilities = _container.Resolve<IGitUtilities>();
            var errorsAndInfos = new ErrorsAndInfos();
            gitUtilities.Reset(_dotNetEfToyTarget.Folder(), _dotNetEfToyHeadTipSha, errorsAndInfos);
            Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
            bool yesNo = await NugetUpdateOpportunitiesAsync(_dotNetEfToyTarget, errorsAndInfos);
            Assert.IsFalse(yesNo);
            IPackageUpdateOpportunity packageUpdateOpportunity = await EntityFrameworkNugetUpdateOpportunitiesAsync(_dotNetEfToyTarget,
                true, errorsAndInfos);
            Assert.IsTrue(errorsAndInfos.AnyErrors());
            Assert.IsFalse(packageUpdateOpportunity.YesNo);
            Assert.IsTrue(string.IsNullOrEmpty(packageUpdateOpportunity.PotentialMigrationId));
        }
    }

    [TestMethod]
    public async Task CanUpdateNugetPackagesWithCsProjAndConfigChanges() {
        await CanUpdateNugetPackagesWithCsProjAndConfigChanges(true);
    }

    [TestMethod]
    public async Task CanUpdateNugetPackagesWithCsProjAndConfigChangesNotUsingGit() {
        await CanUpdateNugetPackagesWithCsProjAndConfigChanges(false);
    }

    private async Task CanUpdateNugetPackagesWithCsProjAndConfigChanges(bool usingGit) {
        ISimpleLogger simpleLogger = _container.Resolve<ISimpleLogger>();
        using (simpleLogger.BeginScope(SimpleLoggingScopeId.Create(nameof(CanUpdateNugetPackagesWithCsProjAndConfigChanges)))) {
            IGitUtilities gitUtilities = _container.Resolve<IGitUtilities>();
            var errorsAndInfos = new ErrorsAndInfos();
            IFolder repositoryFolder = _pakledConsumerTarget.Folder();
            gitUtilities.Reset(repositoryFolder, _pakledConsumerHeadTipSha, errorsAndInfos);
            Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
            if (!usingGit) {
                IFolder gitFolder = repositoryFolder.SubFolder(".git");
                Assert.IsTrue(gitFolder.Exists());
                Directory.Move(gitFolder.FullName, gitFolder.FullName.Replace(".git", ".nogit"));
            }

            IFolder solutionFolder = usingGit ? repositoryFolder.SubFolder("src") : repositoryFolder;
            IPackageReferencesScanner packageReferencesScanner = _container.Resolve<IPackageReferencesScanner>();
            var dependencyErrorsAndInfos = new ErrorsAndInfos();
            IDictionary<string, string> dependencyIdsAndVersions =
                await packageReferencesScanner.DependencyIdsAndVersionsAsync(solutionFolder.FullName, true, false, dependencyErrorsAndInfos);
            MakeCsProjAndConfigChange();
            errorsAndInfos = new ErrorsAndInfos();
            YesNoInconclusive yesNoInconclusive = await UpdateNugetPackagesAsync(repositoryFolder, usingGit, errorsAndInfos);
            Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
            Assert.IsTrue(yesNoInconclusive.YesNo);
            Assert.IsFalse(yesNoInconclusive.Inconclusive);
            errorsAndInfos = new ErrorsAndInfos();
            yesNoInconclusive.YesNo = await NugetUpdateOpportunitiesAsync(_pakledConsumerTarget, errorsAndInfos);
            Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
            Assert.IsFalse(yesNoInconclusive.YesNo);
            IDictionary<string, string> dependencyIdsAndVersionsAfterUpdate =
                await packageReferencesScanner.DependencyIdsAndVersionsAsync(solutionFolder.FullName, true, false, dependencyErrorsAndInfos);
            Assert.HasCount(dependencyIdsAndVersions.Count, dependencyIdsAndVersionsAfterUpdate,
                            $"Project had {dependencyIdsAndVersions.Count} package/-s before update, {dependencyIdsAndVersionsAfterUpdate.Count} afterwards");
            Assert.IsTrue(dependencyIdsAndVersions.All(i => dependencyIdsAndVersionsAfterUpdate.ContainsKey(i.Key)), "Package id/-s have changed");
            Assert.Contains(i => dependencyIdsAndVersionsAfterUpdate[i.Key].ToString() != i.Value.ToString(), dependencyIdsAndVersions, "No package update was made");
        }
    }

    [TestMethod]
    public async Task CanDetermineThatThereIsNoNugetPackageToUpdateWithCsProjAndConfigChanges() {
        ISimpleLogger simpleLogger = _container.Resolve<ISimpleLogger>();
        using (simpleLogger.BeginScope(SimpleLoggingScopeId.Create(nameof(CanDetermineThatThereIsNoNugetPackageToUpdateWithCsProjAndConfigChanges)))) {
            var errorsAndInfos = new ErrorsAndInfos();
            YesNoInconclusive yesNoInconclusive = await UpdateNugetPackagesAsync(_pakledConsumerTarget.Folder(), true, errorsAndInfos);
            Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
            if (yesNoInconclusive.YesNo) {
                return;
            }

            MakeCsProjAndConfigChange();
            errorsAndInfos = new ErrorsAndInfos();
            yesNoInconclusive = await UpdateNugetPackagesAsync(_pakledConsumerTarget.Folder(), true, errorsAndInfos);
            Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
            Assert.IsFalse(yesNoInconclusive.YesNo);
            Assert.IsFalse(yesNoInconclusive.Inconclusive);
        }
    }

    [TestMethod]
    public async Task ErrorWhenAskedToUpdateNugetPackagesWithCsChange() {
        ISimpleLogger simpleLogger = _container.Resolve<ISimpleLogger>();
        using (simpleLogger.BeginScope(SimpleLoggingScopeId.Create(nameof(ErrorWhenAskedToUpdateNugetPackagesWithCsChange)))) {
            MakeCsChange();
            var errorsAndInfos = new ErrorsAndInfos();
            YesNoInconclusive yesNoInconclusive = await UpdateNugetPackagesAsync(_pakledConsumerTarget.Folder(), true, errorsAndInfos);
            Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
            Assert.IsFalse(yesNoInconclusive.YesNo);
            Assert.IsTrue(yesNoInconclusive.Inconclusive);
        }
    }

    private static async Task<bool> NugetUpdateOpportunitiesAsync(ITestTargetFolder target, IErrorsAndInfos errorsAndInfos) {
        INugetPackageUpdater sut = _container.Resolve<INugetPackageUpdater>();
        bool yesNo = await sut.AreThereNugetUpdateOpportunitiesAsync(
            target.Folder(), "master", errorsAndInfos);
        Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
        bool yesNo2 = await sut.AreThereNugetUpdateOpportunitiesForSolutionAsync(
            target.Folder().SubFolder("src"), "master", errorsAndInfos);
        Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
        return yesNo && yesNo2;
    }

    private static async Task<IPackageUpdateOpportunity> EntityFrameworkNugetUpdateOpportunitiesAsync(ITestTargetFolder target,
            bool mayFail, IErrorsAndInfos errorsAndInfos) {
        INugetPackageUpdater sut = _container.Resolve<INugetPackageUpdater>();
        IPackageUpdateOpportunity packageUpdateOpportunity = await sut.AreThereEntityFrameworkNugetUpdateOpportunitiesAsync(
            target.Folder(), "master", errorsAndInfos);
        if (!mayFail) {
            Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
        }
        return packageUpdateOpportunity;
    }

    private static async Task<YesNoInconclusive> UpdateNugetPackagesAsync(IFolder targetFolder, bool usingGit, IErrorsAndInfos errorsAndInfos) {
        INugetPackageUpdater sut = _container.Resolve<INugetPackageUpdater>();
        YesNoInconclusive yesNoInconclusive = await sut.UpdateNugetPackagesInRepositoryAsync(targetFolder, "master", usingGit,
            errorsAndInfos, CancellationToken.None);
        Assert.IsFalse(errorsAndInfos.Errors.Any(), errorsAndInfos.ErrorsPlusRelevantInfos());
        return yesNoInconclusive;
    }

    private static void MakeCsChange() {
        File.WriteAllText(_pakledConsumerTarget.FullName() + @"\src\Cs.cs", "Cs.cs");
    }

    private static void MakeCsProjAndConfigChange() {
        File.WriteAllText(_pakledConsumerTarget.FullName() + @"\src\CsProj.csproj", "CsProj.csproj");
        File.WriteAllText(_pakledConsumerTarget.FullName() + @"\src\Config.config", "Config.config");
    }
}