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

	internal struct PendingEgg<T> where T : class
	{
		public T Item;
		public int ReadyTick;

		public PendingEgg ( T item , int readyTick )
		{
			Item = item;
			ReadyTick = readyTick;
		}
	}

	public class AllowEggsMapComponent : MapComponent
	{
		internal const int k_spawn_delay_ticks = 30; // ~0.5s at 1x speed so SetForbidden(true) after GenSpawn completes first

		static readonly Dictionary<ThingDef, EggKind> s_eggDefCache = new Dictionary<ThingDef, EggKind>();
		static List<ThingDef> s_allEggDefs;

		HashSet<Thing> _allowedAlready;
		readonly List<PendingEgg<Thing>> _pending = new List<PendingEgg<Thing>>();
		readonly HashSet<Thing> _pendingSet = new HashSet<Thing>();
		List<Thing> _pendingScribe;
		int _nextReadyTick = int.MaxValue;
		bool _initializedOnMap = false;
		bool _subscribed = false;

		AllowEggsModSettings _settings;
		TickManager _tickManager;

		public AllowEggsMapComponent ( Map map ) : base(map)
		{
			_allowedAlready = new HashSet<Thing>();
			_settings = LoadedModManager
				.GetMod<AllowEggsMod>()
				?.GetSettings<AllowEggsModSettings>() ?? new AllowEggsModSettings();
			_tickManager = Find.TickManager;
		}

		public override void FinalizeInit ()
		{
			base.FinalizeInit();

			if( !_subscribed && map?.events != null )
			{
				map.events.ThingSpawned += OnThingSpawned;
				map.events.ThingDespawned += OnThingDespawned;
				map.events.CellFogChanged += OnCellFogChanged;
				_subscribed = true;
			}

			int ticksGame = _tickManager?.TicksGame ?? 0;

			if( _pendingScribe != null )
			{
				for( int i=0 ; i<_pendingScribe.Count ; i++ )
				{
					Thing t = _pendingScribe[i];
					if( t != null && !t.Destroyed && t.Spawned )
						EnqueuePending(t, ticksGame);
				}
				_pendingScribe = null;
			}

			// One-time initial scan via O(1) ThingsOfDef per known egg ThingDef (never scans HaulableEver)
			if( !_initializedOnMap )
			{
				_initializedOnMap = true;
				var eggDefs = GetAllEggDefs();
				if( map?.listerThings != null )
				{
					Faction playerFaction = Faction.OfPlayer;
					for( int d=0 ; d<eggDefs.Count ; d++ )
					{
						var list = map.listerThings.ThingsOfDef(eggDefs[d]);
						for( int i=0 ; i<list.Count ; i++ )
						{
							Thing thing = list[i];
							if( thing != null
								&& !thing.Destroyed
								&& thing.IsForbidden(playerFaction)
								&& !thing.Fogged()
								&& !_allowedAlready.Contains(thing) )
							{
								EnqueuePending(thing, ticksGame);
							}
						}
					}
				}
			}
		}

		public override void MapRemoved ()
		{
			if( _subscribed && map?.events != null )
			{
				map.events.ThingSpawned -= OnThingSpawned;
				map.events.ThingDespawned -= OnThingDespawned;
				map.events.CellFogChanged -= OnCellFogChanged;
				_subscribed = false;
			}
			_pending.Clear();
			_pendingSet.Clear();
			_nextReadyTick = int.MaxValue;
			base.MapRemoved();
		}

		void OnThingSpawned ( Thing thing )
		{
			if( thing == null || thing.Destroyed || thing.def == null )
				return;

			if( ClassifyEggDefCached(thing.def) != EggKind.None )
			{
				int ticksGame = _tickManager?.TicksGame ?? 0;
				EnqueuePending(thing, ticksGame + k_spawn_delay_ticks);
			}
		}

		void OnThingDespawned ( Thing thing )
		{
			if( thing == null )
				return;

			_allowedAlready.Remove(thing);
			if( _pendingSet.Remove(thing) )
			{
				for( int i=_pending.Count-1 ; i>=0 ; i-- )
				{
					if( ReferenceEquals(_pending[i].Item, thing) )
					{
						_pending.RemoveAt(i);
						break;
					}
				}
				if( _pending.Count == 0 )
					_nextReadyTick = int.MaxValue;
			}
		}

		void OnCellFogChanged ( IntVec3 cell , bool fogged )
		{
			if( fogged || map == null )
				return;

			var things = cell.GetThingList(map);
			for( int i=0 ; i<things.Count ; i++ )
				OnThingSpawned(things[i]);
		}

		void EnqueuePending ( Thing thing , int readyTick )
		{
			if( _pendingSet.Add(thing) )
			{
				_pending.Add(new PendingEgg<Thing>(thing, readyTick));
				if( readyTick < _nextReadyTick )
					_nextReadyTick = readyTick;
			}
		}

		public override void MapComponentTick ()
		{
			// Fast path: 0 work when no eggs are pending
			if( _pending.Count == 0 )
				return;

			int ticksGame = _tickManager.TicksGame;
			if( ticksGame < _nextReadyTick )
				return;

			if( !_settings.allow || (!_settings.allowFertilized && !_settings.allowUnfertilized) )
			{
				_pending.Clear();
				_pendingSet.Clear();
				_nextReadyTick = int.MaxValue;
				return;
			}

			Faction playerFaction = Faction.OfPlayer;
			_nextReadyTick = ProcessPendingEggs(
				pending: _pending ,
				pendingSet: _pendingSet ,
				allowedAlready: _allowedAlready ,
				ticksGame: ticksGame ,
				shouldAllow: thing => ShouldAllowEgg(
					isDestroyed: thing.Destroyed || !thing.Spawned ,
					isForbidden: thing.IsForbidden(playerFaction) ,
					isFogged: thing.Fogged() ,
					isAlreadyAllowed: _allowedAlready.Contains(thing) ,
					isEgg: IsEggAllowedBySettings(ClassifyEggDefCached(thing.def), _settings)
				) ,
				allowAction: thing => thing.SetForbidden( false , warnOnFail:false )
			);
		}

		static List<ThingDef> GetAllEggDefs ()
		{
			if( s_allEggDefs != null )
				return s_allEggDefs;

			s_allEggDefs = new List<ThingDef>();
			var allDefs = DefDatabase<ThingDef>.AllDefsListForReading;
			for( int i=0 ; i<allDefs.Count ; i++ )
			{
				ThingDef def = allDefs[i];
				if( def != null && def.EverHaulable && ClassifyEggDefCached(def) != EggKind.None )
					s_allEggDefs.Add(def);
			}
			return s_allEggDefs;
		}

		internal static EggKind ClassifyEggDefCached ( ThingDef def )
		{
			if( def == null )
				return EggKind.None;

			if( s_eggDefCache.TryGetValue(def, out EggKind cached) )
				return cached;

			EggKind computed = ClassifyEggDef(
				def: def ,
				hasHatcherComp: def.HasComp(typeof(CompHatcher)) ,
				eggsFertilized: ThingCategoryDefOf.EggsFertilized ,
				eggsUnfertilized: ThingCategoryDefOf.EggsUnfertilized
			);
			s_eggDefCache[def] = computed;
			return computed;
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

		internal static int ProcessPendingEggs<T> (
			List<PendingEgg<T>> pending ,
			HashSet<T> pendingSet ,
			HashSet<T> allowedAlready ,
			int ticksGame ,
			Func<T, bool> shouldAllow ,
			Action<T> allowAction ) where T : class
		{
			int nextReady = int.MaxValue;
			for( int i=pending.Count-1 ; i>=0 ; i-- )
			{
				PendingEgg<T> entry = pending[i];
				if( entry.ReadyTick > ticksGame )
				{
					if( entry.ReadyTick < nextReady )
						nextReady = entry.ReadyTick;
					continue;
				}

				pending.RemoveAt(i);
				pendingSet.Remove(entry.Item);

				if( entry.Item != null && shouldAllow(entry.Item) )
				{
					allowedAlready.Add(entry.Item);
					allowAction(entry.Item);
				}
			}

			return nextReady;
		}

		public override void ExposeData ()
		{
			if( Scribe.mode == LoadSaveMode.Saving )
			{
				_allowedAlready?.RemoveWhere( t => t == null || t.Destroyed );
				_pendingScribe = new List<Thing>(_pending.Count);
				for( int i=0 ; i<_pending.Count ; i++ )
				{
					Thing t = _pending[i].Item;
					if( t != null && !t.Destroyed )
						_pendingScribe.Add(t);
				}
			}

			Scribe_Values.Look( ref _initializedOnMap , nameof(_initializedOnMap) , defaultValue:false );
			Scribe_Collections.Look( ref _allowedAlready , false , nameof(_allowedAlready) , LookMode.Reference );
			Scribe_Collections.Look( ref _pendingScribe , nameof(_pendingScribe) , LookMode.Reference );

			if( _allowedAlready == null )
				_allowedAlready = new HashSet<Thing>();

			if( Scribe.mode == LoadSaveMode.Saving )
				_pendingScribe = null;

			base.ExposeData();
		}

	}
}
