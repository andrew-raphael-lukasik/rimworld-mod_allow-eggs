using UnityEngine;
using Verse;

namespace AllowEggs
{
	public class AllowEggsMod : Mod
	{
		AllowEggsModSettings _settings;

		public AllowEggsMod ( ModContentPack content )
			: base( content )
			=> _settings = GetSettings<AllowEggsModSettings>();

		public override string SettingsCategory () => "Allow Eggs";

		public override void DoSettingsWindowContents ( Rect rect )
		{
			var listing = new Listing_Standard();
			listing.Begin(rect);
			{
				listing.CheckboxLabeled( "Allow" , ref _settings.allow , "Enable or disable auto-allowing wild eggs." );
				listing.Gap(6f);
				listing.CheckboxLabeled( "Allow fertilized eggs" , ref _settings.allowFertilized , "Auto-allow fertilized eggs laid by wild animals." );
				listing.CheckboxLabeled( "Allow unfertilized eggs" , ref _settings.allowUnfertilized , "Auto-allow unfertilized eggs laid by wild animals." );

				listing.Gap(12f);
				if( listing.ButtonText("Reset to defaults") )
					_settings.Reset();
			}
			listing.End();
			base.DoSettingsWindowContents(rect);
		}
	}
}
