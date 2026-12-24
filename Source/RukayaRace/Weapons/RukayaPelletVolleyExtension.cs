using Verse;

namespace RukayaRace.Weapons
{
    /// <summary>
    /// Configures multi-pellet volley firing for Rukaya pump shotguns.
    /// </summary>
    public class RukayaPelletVolleyExtension : DefModExtension
    {
        public int pelletCount = 5;
        public float coneHalfAngleDeg = 5.5f;
    }
}
