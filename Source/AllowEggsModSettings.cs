using Verse;

namespace AllowEggs
{
	public class AllowEggsModSettings : ModSettings
	{
		public bool allow = true;
		public bool allowFertilized = true;
		public bool allowUnfertilized = true;

		public void Reset ()
		{
			allow = true;
			allowFertilized = true;
			allowUnfertilized = true;
		}

		public override void ExposeData ()
		{
			Scribe_Values.Look( ref allow , nameof(allow) , defaultValue:true );
			Scribe_Values.Look( ref allowFertilized , nameof(allowFertilized) , defaultValue:true );
			Scribe_Values.Look( ref allowUnfertilized , nameof(allowUnfertilized) , defaultValue:true );
			base.ExposeData();
		}
	}
}
