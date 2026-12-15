using System.Collections.Generic;
using Verse;
using RimWorld;

namespace AllowEggs
{
	public class AllowEggsMapComponent : MapComponent
	{

		const int k_ticks_threshold = 3317;
		int _ticks = 0;
		/// <remarks> A HashSet to list eggs that were allowed already so we don't do that again. </remarks>
		HashSet<Thing> _allowedAlready;

		public AllowEggsMapComponent ( Map map ) : base(map)
		{
			_allowedAlready = new HashSet<Thing>();
		}

		public override void MapComponentTick ()
		{
			if( ++_ticks >= k_ticks_threshold )
			{
				Routine();
				_ticks = 0;
			}
		}

		static bool IsEgg ( Thing thing )
		{
			ThingDef def = thing.def;
			if( def == null )
				return false;

			if( def.IsWithinCategory(ThingCategoryDefOf.EggsFertilized)
				|| def.IsWithinCategory(ThingCategoryDefOf.EggsUnfertilized) )
				return true;

			if( thing.TryGetComp<CompHatcher>() != null )
				return true;

			return def.defName != null && def.defName.StartsWith("Egg");
		}

		void Routine ()
		{
			Faction playerFaction = Faction.OfPlayer;
			var list = map.listerThings.ThingsInGroup( ThingRequestGroup.HaulableEver );
			for( int i=0 ; i<list.Count ; i++ )
			{
				Thing thing = list[i];
				if(
						thing != null
					&&	!thing.Destroyed
					&&	thing.IsForbidden(playerFaction)
					&&	!thing.Fogged()
					&&	!_allowedAlready.Contains(thing)
					&&	IsEgg(thing)
				)
				{
					_allowedAlready.Add(thing);
					thing.SetForbidden( false , warnOnFail:false );
				}
			}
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
