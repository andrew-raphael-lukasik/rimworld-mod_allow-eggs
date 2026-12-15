using System;
using System.Collections.Generic;
using Verse;
using RimWorld;

namespace AllowEggs
{
	public class AllowEggsMapComponent : MapComponent
	{

		internal const int k_ticks_threshold = 3317;
		int _ticks = 0;
		/// <remarks> A HashSet to list eggs that were allowed already so we don't do that again. </remarks>
		HashSet<Thing> _allowedAlready;

		public AllowEggsMapComponent ( Map map ) : base(map)
		{
			_allowedAlready = new HashSet<Thing>();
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

		internal static bool IsEggDef (
			ThingDef def ,
			bool hasHatcherComp ,
			ThingCategoryDef eggsFertilized ,
			ThingCategoryDef eggsUnfertilized )
		{
			if( def == null )
				return false;

			if( (eggsFertilized != null && def.IsWithinCategory(eggsFertilized))
				|| (eggsUnfertilized != null && def.IsWithinCategory(eggsUnfertilized)) )
				return true;

			if( hasHatcherComp )
				return true;

			return def.defName != null && def.defName.StartsWith("Egg");
		}

		static bool IsEgg ( Thing thing )
		{
			return IsEggDef(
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
					isEgg: IsEgg(thing)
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
