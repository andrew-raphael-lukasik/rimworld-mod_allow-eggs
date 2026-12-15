using System;
using System.Collections.Generic;
using Verse;
using RimWorld;

namespace AllowEggs
{
	internal enum EggKind
	{
		None,
		Fertilized,
		Unfertilized
	}

	public class AllowEggsMapComponent : MapComponent
	{

		internal const int k_ticks_threshold = 3317;
		int _ticks = 0;
		/// <remarks> A HashSet to list eggs that were allowed already so we don't do that again. </remarks>
		HashSet<Thing> _allowedAlready;
		AllowEggsModSettings _settings;

		public AllowEggsMapComponent ( Map map ) : base(map)
		{
			_allowedAlready = new HashSet<Thing>();
			_settings = LoadedModManager
				.GetMod<AllowEggsMod>()
				?.GetSettings<AllowEggsModSettings>() ?? new AllowEggsModSettings();
		}

		public override void MapComponentTick ()
		{
			if( AdvanceTick(ref _ticks) )
				Routine();
		}

		internal static bool AdvanceTick ( ref int ticks )
		{
			if( ++ticks >= k_ticks_threshold )
			{
				ticks = 0;
				return true;
			}
			return false;
		}

		internal static EggKind ClassifyEggDef (
			ThingDef def ,
			bool hasHatcherComp ,
			ThingCategoryDef eggsFertilized ,
			ThingCategoryDef eggsUnfertilized )
		{
			if( def == null )
				return EggKind.None;

			if( (eggsFertilized != null && def.IsWithinCategory(eggsFertilized)) || hasHatcherComp )
				return EggKind.Fertilized;

			if( eggsUnfertilized != null && def.IsWithinCategory(eggsUnfertilized) )
				return EggKind.Unfertilized;

			if( def.defName != null && def.defName.StartsWith("Egg") )
			{
				if( def.defName.EndsWith("Fertilized") )
					return EggKind.Fertilized;
				return EggKind.Unfertilized;
			}

			return EggKind.None;
		}

		internal static bool IsEggDef (
			ThingDef def ,
			bool hasHatcherComp ,
			ThingCategoryDef eggsFertilized ,
			ThingCategoryDef eggsUnfertilized )
		{
			return ClassifyEggDef(def, hasHatcherComp, eggsFertilized, eggsUnfertilized) != EggKind.None;
		}

		internal static bool IsEggAllowedBySettings ( EggKind kind , AllowEggsModSettings settings )
		{
			if( settings == null || !settings.allow )
				return false;

			switch( kind )
			{
				case EggKind.Fertilized:   return settings.allowFertilized;
				case EggKind.Unfertilized: return settings.allowUnfertilized;
				default:                   return false;
			}
		}

		static EggKind ClassifyEgg ( Thing thing )
		{
			return ClassifyEggDef(
				def: thing.def ,
				hasHatcherComp: thing.TryGetComp<CompHatcher>() != null ,
				eggsFertilized: ThingCategoryDefOf.EggsFertilized ,
				eggsUnfertilized: ThingCategoryDefOf.EggsUnfertilized
			);
		}

		internal static bool ShouldAllowEgg (
			bool isDestroyed ,
			bool isForbidden ,
			bool isFogged ,
			bool isAlreadyAllowed ,
			bool isEgg )
		{
			return !isDestroyed
				&& isForbidden
				&& !isFogged
				&& !isAlreadyAllowed
				&& isEgg;
		}

		internal static void ProcessEggs<T> (
			IReadOnlyList<T> items ,
			HashSet<T> allowedAlready ,
			Func<T, bool> shouldAllow ,
			Action<T> allowAction ) where T : class
		{
			for( int i=0 ; i<items.Count ; i++ )
			{
				T item = items[i];
				if( item != null && shouldAllow(item) )
				{
					allowedAlready.Add(item);
					allowAction(item);
				}
			}
		}

		void Routine ()
		{
			if( !_settings.allow || (!_settings.allowFertilized && !_settings.allowUnfertilized) )
				return;

			Faction playerFaction = Faction.OfPlayer;
			var list = map.listerThings.ThingsInGroup( ThingRequestGroup.HaulableEver );
			ProcessEggs(
				items: list ,
				allowedAlready: _allowedAlready ,
				shouldAllow: thing => ShouldAllowEgg(
					isDestroyed: thing.Destroyed ,
					isForbidden: thing.IsForbidden(playerFaction) ,
					isFogged: thing.Fogged() ,
					isAlreadyAllowed: _allowedAlready.Contains(thing) ,
					isEgg: IsEggAllowedBySettings(ClassifyEgg(thing), _settings)
				) ,
				allowAction: thing => thing.SetForbidden( false , warnOnFail:false )
			);
		}

		public override void ExposeData ()
		{
			_allowedAlready?.RemoveWhere( t => t == null || t.Destroyed );
			Scribe_Collections.Look( ref _allowedAlready , false , nameof(_allowedAlready) , LookMode.Reference );
			if( _allowedAlready == null )
				_allowedAlready = new HashSet<Thing>();
			base.ExposeData();
		}

	}
}
