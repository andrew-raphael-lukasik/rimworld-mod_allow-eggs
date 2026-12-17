using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using RimWorld;
using Verse;
using Xunit;

namespace AllowEggs.Tests
{
	public class AllowEggsTests
	{
		static readonly string ModRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

		static (ThingCategoryDef foods, ThingCategoryDef eggsFert, ThingCategoryDef eggsUnfert, ThingCategoryDef moddedEggSubCat, ThingCategoryDef meat) CreateCategoryTree()
		{
			var foods = new ThingCategoryDef { defName = "Foods" };
			var eggsFert = new ThingCategoryDef { defName = "EggsFertilized", parent = foods };
			var eggsUnfert = new ThingCategoryDef { defName = "EggsUnfertilized", parent = foods };
			var moddedEggSubCat = new ThingCategoryDef { defName = "ModdedExoticEggs", parent = eggsFert };
			var meat = new ThingCategoryDef { defName = "MeatRaw", parent = foods };

			foods.childCategories.Add(eggsFert);
			foods.childCategories.Add(eggsUnfert);
			foods.childCategories.Add(meat);
			eggsFert.childCategories.Add(moddedEggSubCat);

			return (foods, eggsFert, eggsUnfert, moddedEggSubCat, meat);
		}

		// ============================================================
		// 1. Egg detection (vanilla, modded Vanilla Expanded, CompHatcher, fallback)
		// ============================================================

		[Fact]
		public void IsEggDef_VanillaFertilizedAndUnfertilizedEggs_ReturnsTrue()
		{
			var (_, fert, unfert, _, _) = CreateCategoryTree();

			var fertEgg = new ThingDef { defName = "EggChickenFertilized", thingCategories = new List<ThingCategoryDef> { fert } };
			var unfertEgg = new ThingDef { defName = "EggChickenUnfertilized", thingCategories = new List<ThingCategoryDef> { unfert } };

			Assert.True(AllowEggsMapComponent.IsEggDef(fertEgg, hasHatcherComp: true, fert, unfert));
			Assert.True(AllowEggsMapComponent.IsEggDef(unfertEgg, hasHatcherComp: false, fert, unfert));
		}

		[Theory]
		[InlineData("AEXP_EggWildGooseFertilized")]
		[InlineData("VAE_WildGooseEgg")]
		[InlineData("AA_GallatrossEgg")]
		public void IsEggDef_ModdedEggWithPrefixInCategory_ReturnsTrue(string moddedDefName)
		{
			var (_, fert, unfert, moddedSub, _) = CreateCategoryTree();

			var inFert = new ThingDef { defName = moddedDefName, thingCategories = new List<ThingCategoryDef> { fert } };
			var inUnfert = new ThingDef { defName = moddedDefName, thingCategories = new List<ThingCategoryDef> { unfert } };
			var inSubCat = new ThingDef { defName = moddedDefName, thingCategories = new List<ThingCategoryDef> { moddedSub } };

			Assert.True(AllowEggsMapComponent.IsEggDef(inFert, hasHatcherComp: false, fert, unfert));
			Assert.True(AllowEggsMapComponent.IsEggDef(inUnfert, hasHatcherComp: false, fert, unfert));
			Assert.True(AllowEggsMapComponent.IsEggDef(inSubCat, hasHatcherComp: false, fert, unfert));
		}

		[Fact]
		public void IsEggDef_ExoticModdedEggWithCompHatcherOnly_ReturnsTrue()
		{
			var (_, fert, unfert, _, _) = CreateCategoryTree();
			var alienPod = new ThingDef { defName = "AlienSpawnPod", thingCategories = null };

			Assert.True(AllowEggsMapComponent.IsEggDef(alienPod, hasHatcherComp: true, fert, unfert));
		}

		[Fact]
		public void IsEggDef_LegacyEggPrefixFallbackWithoutCategory_ReturnsTrue()
		{
			var (_, fert, unfert, _, _) = CreateCategoryTree();
			var legacyEgg = new ThingDef { defName = "EggMystery", thingCategories = null };

			Assert.True(AllowEggsMapComponent.IsEggDef(legacyEgg, hasHatcherComp: false, fert, unfert));
		}

		[Theory]
		[InlineData("Meat_Deer")]
		[InlineData("RawBerries")]
		[InlineData("MealSimple")]
		[InlineData("ChunkGranite")]
		[InlineData("Gun_Autopistol")]
		public void IsEggDef_NonEggs_ReturnsFalse(string nonEggDefName)
		{
			var (_, fert, unfert, _, meat) = CreateCategoryTree();
			var item = new ThingDef { defName = nonEggDefName, thingCategories = new List<ThingCategoryDef> { meat } };

			Assert.False(AllowEggsMapComponent.IsEggDef(item, hasHatcherComp: false, fert, unfert));
		}

		[Fact]
		public void IsEggDef_NullDefOrNullCategories_DoesNotThrow()
		{
			var (_, fert, unfert, _, _) = CreateCategoryTree();

			Assert.False(AllowEggsMapComponent.IsEggDef(null!, false, fert, unfert));
			Assert.False(AllowEggsMapComponent.IsEggDef(new ThingDef { defName = null, thingCategories = null }, false, fert, unfert));
			Assert.False(AllowEggsMapComponent.IsEggDef(new ThingDef { defName = "Rock", thingCategories = null }, false, null!, null!));
		}

		// ============================================================
		// 2. Scan workflow, fogged->unfogged, permanent forbid, tick timing
		// ============================================================

		sealed class FakeEgg
		{
			public bool Destroyed = false;
			public bool Forbidden = true;
			public bool Fogged = false;
			public bool IsEgg = true;
		}

		[Fact]
		public void ProcessPendingEggs_RespectsSpawnDelayPermanentForbidAndUnfog()
		{
			var allowedAlready = new HashSet<FakeEgg>();
			var visibleEgg = new FakeEgg { Forbidden = true, Fogged = false };
			var foggedEgg = new FakeEgg { Forbidden = true, Fogged = true };
			var berry = new FakeEgg { Forbidden = true, IsEgg = false };

			var pending = new List<PendingEgg<FakeEgg>>
			{
				new PendingEgg<FakeEgg>(visibleEgg, 130),
				new PendingEgg<FakeEgg>(foggedEgg, 130),
				new PendingEgg<FakeEgg>(berry, 130)
			};
			var pendingSet = new HashSet<FakeEgg> { visibleEgg, foggedEgg, berry };

			int allowCalls = 0;
			int callerThread = Environment.CurrentManagedThreadId;
			int actionThread = -1;

			// Before readyTick: nothing processed, nextReadyTick == 130
			int next = AllowEggsMapComponent.ProcessPendingEggs(
				pending, pendingSet, allowedAlready, ticksGame: 110,
				shouldAllow: e => AllowEggsMapComponent.ShouldAllowEgg(
					e.Destroyed, e.Forbidden, e.Fogged, allowedAlready.Contains(e), e.IsEgg),
				allowAction: e => { actionThread = Environment.CurrentManagedThreadId; e.Forbidden = false; allowCalls++; });

			Assert.Equal(130, next);
			Assert.True(visibleEgg.Forbidden);
			Assert.Equal(0, allowCalls);

			// At readyTick: visibleEgg allowed synchronously; foggedEgg & berry ignored
			next = AllowEggsMapComponent.ProcessPendingEggs(
				pending, pendingSet, allowedAlready, ticksGame: 130,
				shouldAllow: e => AllowEggsMapComponent.ShouldAllowEgg(
					e.Destroyed, e.Forbidden, e.Fogged, allowedAlready.Contains(e), e.IsEgg),
				allowAction: e => { actionThread = Environment.CurrentManagedThreadId; e.Forbidden = false; allowCalls++; });

			Assert.Equal(int.MaxValue, next);
			Assert.False(visibleEgg.Forbidden);
			Assert.True(foggedEgg.Forbidden);
			Assert.True(berry.Forbidden);
			Assert.Equal(1, allowCalls);
			Assert.Equal(callerThread, actionThread);
			Assert.Empty(pending);
			Assert.Contains(visibleEgg, allowedAlready);
			Assert.DoesNotContain(foggedEgg, allowedAlready);

			// Player forbids visibleEgg permanently; CellFogChanged re-enqueues foggedEgg once unfogged
			visibleEgg.Forbidden = true;
			foggedEgg.Fogged = false;
			pending.Add(new PendingEgg<FakeEgg>(foggedEgg, 200));
			pendingSet.Add(foggedEgg);

			next = AllowEggsMapComponent.ProcessPendingEggs(
				pending, pendingSet, allowedAlready, ticksGame: 200,
				shouldAllow: e => AllowEggsMapComponent.ShouldAllowEgg(
					e.Destroyed, e.Forbidden, e.Fogged, allowedAlready.Contains(e), e.IsEgg),
				allowAction: e => { e.Forbidden = false; allowCalls++; });

			Assert.Equal(int.MaxValue, next);
			Assert.True(visibleEgg.Forbidden);
			Assert.False(foggedEgg.Forbidden);
			Assert.Equal(2, allowCalls);
		}

		[Fact]
		public void ClassifyEggDef_AndSettings_FiltersFertilizedAndUnfertilizedSeparately()
		{
			var (_, fert, unfert, _, _) = CreateCategoryTree();
			var fertEgg = new ThingDef { defName = "VAE_WildGooseEggFert", thingCategories = new List<ThingCategoryDef> { fert } };
			var unfertEgg = new ThingDef { defName = "VAE_WildGooseEggUnfert", thingCategories = new List<ThingCategoryDef> { unfert } };

			EggKind fertKind = AllowEggsMapComponent.ClassifyEggDef(fertEgg, false, fert, unfert);
			EggKind unfertKind = AllowEggsMapComponent.ClassifyEggDef(unfertEgg, false, fert, unfert);
			Assert.Equal(EggKind.Fertilized, fertKind);
			Assert.Equal(EggKind.Unfertilized, unfertKind);

			var onlyUnfert = new AllowEggsModSettings { allow = true, allowFertilized = false, allowUnfertilized = true };
			Assert.False(AllowEggsMapComponent.IsEggAllowedBySettings(fertKind, onlyUnfert));
			Assert.True(AllowEggsMapComponent.IsEggAllowedBySettings(unfertKind, onlyUnfert));

			var disabled = new AllowEggsModSettings { allow = false, allowFertilized = true, allowUnfertilized = true };
			Assert.False(AllowEggsMapComponent.IsEggAllowedBySettings(fertKind, disabled));
			Assert.False(AllowEggsMapComponent.IsEggAllowedBySettings(unfertKind, disabled));

			onlyUnfert.Reset();
			Assert.True(onlyUnfert.allow);
			Assert.True(onlyUnfert.allowFertilized);
			Assert.True(onlyUnfert.allowUnfertilized);
		}

		[Fact]
		public void Settings_RealScribeRoundTrip_PersistsFertilizedAndUnfertilizedFlags()
		{
			var dataField = typeof(Prefs).GetField("data", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
			if (dataField != null && dataField.GetValue(null) == null)
				dataField.SetValue(null, Activator.CreateInstance(dataField.FieldType));

			string tmpFile = Path.Combine(Path.GetTempPath(), $"allow_eggs_settings_{Guid.NewGuid():N}.xml");
			try
			{
				var saved = new AllowEggsModSettings { allow = true, allowFertilized = false, allowUnfertilized = true };
				Scribe.saver.InitSaving(tmpFile, "ModSettings");
				saved.ExposeData();
				Scribe.saver.FinalizeSaving();

				var loaded = new AllowEggsModSettings();
				Scribe.loader.InitLoading(tmpFile);
				loaded.ExposeData();
				Scribe.loader.FinalizeLoading();

				Assert.True(loaded.allow);
				Assert.False(loaded.allowFertilized);
				Assert.True(loaded.allowUnfertilized);
			}
			finally
			{
				if (File.Exists(tmpFile)) File.Delete(tmpFile);
			}
		}

		// ============================================================
		// 3. Packaging & RimWorld 1.7 binary compatibility
		// ============================================================

		[Fact]
		public void AboutXml_IsValidAndDeclaresRimWorld17Support()
		{
			string path = Path.Combine(ModRoot, "About", "About.xml");
			Assert.True(File.Exists(path));

			var doc = XDocument.Load(path);
			var meta = doc.Element("ModMetaData");
			Assert.NotNull(meta);
			Assert.Equal("AndrewRaphaelLukasik.AllowEggs", meta!.Element("packageId")?.Value);

			var versions = meta.Element("supportedVersions")!.Elements("li").Select(e => e.Value).ToList();
			Assert.Contains("1.7", versions);
			Assert.Contains("1.6", versions);
		}

		[Fact]
		public void CompiledAssembly17_ExistsCleanlyAndHasNoTaskRunOrUnresolvedRefs()
		{
			string asmDir = Path.Combine(ModRoot, "1.7", "Assemblies");
			Assert.True(Directory.Exists(asmDir));

			var files = Directory.GetFiles(asmDir).Select(Path.GetFileName).ToList();
			Assert.Single(files);
			Assert.Equal("AllowEggs.dll", files[0]);

			Assembly asm = typeof(AllowEggsMapComponent).Assembly;
			foreach (var type in asm.GetTypes())
			{
				foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
				{
					if (!method.IsAbstract && !method.ContainsGenericParameters)
						RuntimeHelpers.PrepareMethod(method.MethodHandle);
				}
			}

			using var fs = File.OpenRead(Path.Combine(asmDir, "AllowEggs.dll"));
			using var pe = new PEReader(fs);
			var md = pe.GetMetadataReader();
			var referencedTypeNamespaces = md.TypeReferences
				.Select(h => md.GetString(md.GetTypeReference(h).Namespace))
				.ToList();
			Assert.DoesNotContain(referencedTypeNamespaces, ns => ns.StartsWith("System.Threading.Tasks", StringComparison.Ordinal));
		}
	}
}
