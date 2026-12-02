using System;
using System.Collections.Generic;
using System.Linq;
using ArchiSteamFarm.Helpers.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SteamKit2;

namespace FreePackages.Tests;

[DeploymentItem("TestData")]
[TestClass]
public sealed class QueueOrder {
	private static readonly HashSet<EPackageType> ActivationTypes = [EPackageType.App, EPackageType.Sub, EPackageType.Playtest];
	private const EAppType GamesAndDLC = EAppType.Game | EAppType.DLC;

	private static List<Package> Drain(BotCache botCache, EAppType prioritizedTypes) {
		List<Package> order = new();
		while (botCache.GetNextPackage(ActivationTypes, prioritizedTypes) is Package package) {
			order.Add(package);
			botCache.Packages.Remove(package);
		}

		return order;
	}

	[TestMethod]
	public void ActivatesPrioritizedTypesBeforeEverythingElse() {
		using BotCache botCache = new();
		for (uint id = 1; id <= 50; id++) {
			botCache.Packages.Add(new Package(EPackageType.App, id, appType: EAppType.Demo));
		}
		botCache.Packages.Add(new Package(EPackageType.Playtest, 100, appType: EAppType.Beta));
		botCache.Packages.Add(new Package(EPackageType.App, 101, appType: EAppType.Application));
		botCache.Packages.Add(new Package(EPackageType.App, 102));
		botCache.Packages.Add(new Package(EPackageType.App, 200, appType: EAppType.Game));
		botCache.Packages.Add(new Package(EPackageType.App, 201, appType: EAppType.DLC));
		botCache.Packages.Add(new Package(EPackageType.Sub, 202, appType: EAppType.Game | EAppType.Demo));

		List<Package> order = Drain(botCache, GamesAndDLC);

		CollectionAssert.AreEquivalent(new uint[] { 200, 201, 202 }, order.Take(3).Select(x => x.ID).ToArray());
		Assert.AreEqual(56, order.Count);
		Assert.AreEqual(56, order.Select(x => (x.Type, x.ID)).Distinct().Count());
	}

	[TestMethod]
	public void StartedTimeLimitedPackagesStayFirst() {
		ulong now = DateUtils.DateTimeToUnixTime(DateTime.UtcNow);
		using BotCache botCache = new();
		botCache.Packages.Add(new Package(EPackageType.App, 1, appType: EAppType.Game));
		botCache.Packages.Add(new Package(EPackageType.Sub, 2, startTime: now - 3600, appType: EAppType.Demo));
		botCache.Packages.Add(new Package(EPackageType.Sub, 3, startTime: now + 3600, appType: EAppType.Game));

		List<Package> order = Drain(botCache, GamesAndDLC);

		CollectionAssert.AreEqual(new uint[] { 2, 1 }, order.Select(x => x.ID).ToArray());
	}

	[TestMethod]
	public void UnsetPriorityKeepsUpstreamOrder() {
		using BotCache botCache = new();
		botCache.Packages.Add(new Package(EPackageType.App, 1, appType: EAppType.Demo));
		botCache.Packages.Add(new Package(EPackageType.App, 2, appType: EAppType.Game));
		botCache.Packages.Add(new Package(EPackageType.RemoveApp, 3));

		Package firstQueued = botCache.Packages.First(x => ActivationTypes.Contains(x.Type));

		Assert.AreSame(firstQueued, botCache.GetNextPackage(ActivationTypes));
	}

	[TestMethod]
	public void SubIsPrioritizedByTheAppsItGrants() {
		FilterablePackage gameSub = new(KeyValue.LoadAsText("package_with_single_app.txt"));
		gameSub.AddPackageContents(new List<KeyValue>() { KeyValue.LoadAsText("package_with_single_app_app_1.txt") });
		FilterableApp demo = new(KeyValue.LoadAsText("demo_which_will_be_removed.txt"));

		using BotCache botCache = new();
		botCache.Packages.Add(new Package(EPackageType.App, demo.ID, appType: demo.Type));
		botCache.Packages.Add(new Package(EPackageType.Sub, gameSub.ID, appType: gameSub.ContentTypes));

		Package? next = botCache.GetNextPackage(ActivationTypes, GamesAndDLC);

		Assert.AreEqual(gameSub.ID, next?.ID);
		Assert.AreEqual(EPackageType.Sub, next?.Type);
	}

	[TestMethod]
	public void QueuedPackagesWithoutAppTypeLoadAsUnclassified() {
		string legacyCache = """{"Packages":[{"Type":0,"ID":521200,"FilterHash":2021215747},{"Type":2,"ID":4195110,"FilterHash":2021215747}]}""";

		BotCache? botCache = legacyCache.ToJsonObject<BotCache>();

		Assert.IsNotNull(botCache);
		Assert.AreEqual(2, botCache.Packages.Count);
		Assert.IsTrue(botCache.Packages.All(x => x.AppType == null));

		Package game = botCache.Packages.First(x => x.ID == 521200);
		game.AppType = EAppType.Game;
		BotCache? reloaded = botCache.ToJsonText().ToJsonObject<BotCache>();

		Assert.AreEqual(EAppType.Game, reloaded?.Packages.First(x => x.ID == 521200).AppType);
		Assert.IsNull(reloaded?.Packages.First(x => x.ID == 4195110).AppType);
	}
}
