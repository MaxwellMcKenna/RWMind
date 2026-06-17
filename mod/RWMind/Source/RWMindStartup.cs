using Verse;

namespace RWMind
{
    // Runs once at game startup, right after all Defs are loaded.
    // Proves the mod's assembly compiled, loaded, and executed.
    [StaticConstructorOnStartup]
    public static class RWMindStartup
    {
        static RWMindStartup()
        {
            Log.Message("[RWMind] v0 scaffold loaded — toolchain OK, StaticConstructorOnStartup ran.");
        }
    }
}
