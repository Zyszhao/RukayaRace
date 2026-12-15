using HarmonyLib;
using RimWorld;
using Verse;

namespace RukayaRace.Genetics
{
    public class ThoughtWorker_RukayaWeatherSensitive : ThoughtWorker
    {
        protected override ThoughtState CurrentStateInternal(Pawn pawn)
        {
            if (pawn?.Map == null || !pawn.Spawned || pawn.Position.Roofed(pawn.Map))
                return ThoughtState.Inactive;

            WeatherDef weather = pawn.Map.weatherManager.curWeather;
            if (weather == null || !weather.isBad)
                return ThoughtState.Inactive;

            int stage = weather.favorability switch
            {
                Favorability.VeryBad => 2,
                Favorability.Bad => 1,
                _ => 0
            };
            return ThoughtState.ActiveAtStage(stage);
        }
    }
}
