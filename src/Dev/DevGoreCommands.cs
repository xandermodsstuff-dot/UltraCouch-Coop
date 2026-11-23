using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Test bridge commands for blood and gore: which gore zones are hidden by distance (<c>gorezones</c>), the last
    /// blood sprays made and where they went (<c>bleed</c>), and which enemies an Idol protects (<c>blessed</c>).
    /// </summary>
    internal static class DevGoreCommands
    {
        private static string V(Vector3 v)
        {
            return v.ToString("F0");
        }

        public static void Register()
        {
            DevBridge.Register("gorezones", args =>
            {
                // gorezones [all]: gore zones that hide their gore by distance (all: every zone), with what they measure.
                bool all = args.Length > 0 && args[0] == "all";
                SplitSession session = SplitSession.Current;
                return Object.FindObjectsByType<GoreZone>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                    .Where(z => all || z.goreRenderDistance != 0f)
                    .OrderBy(z => Dump.PathOf(z.transform), System.StringComparer.Ordinal)
                    .Select(z => new
                    {
                        path = Dump.PathOf(z.transform),
                        at = V(z.transform.position),
                        z.goreRenderDistance,
                        checkers = z.extraGoreRenderDistanceCheckers?.Where(c => c != null).Select(c => V(c.position)).ToArray(),
                        hidden = z.goreUnrendered,
                        goreOn = z.goreZone != null && z.goreZone.gameObject.activeSelf,
                        gore = z.goreZone != null ? z.goreZone.childCount : -1,
                        gibs = z.gibZone != null ? z.gibZone.childCount : -1,
                        distance = session?.Rigs.Where(r => r?.MainCamera != null)
                            .Select(r => $"p{r.Slot + 1} {Vector3.Distance(r.MainCamera.transform.position, z.transform.position):F0}")
                            .ToArray(),
                    }).ToArray();
            });
            DevBridge.Register("blessed", args => Blessed());
            DevBridge.Register("bleed", args =>
            {
                // bleed [clear]: the last blood sprays the game made (it's watched from the first call on): where each
                // went, whether it's switched on and playing, and what kind it was.
                if (harmony == null)
                {
                    harmony = new Harmony(Plugin.Guid + ".dev-gore");
                    harmony.Patch(
                        AccessTools.Method(typeof(BloodsplatterManager), nameof(BloodsplatterManager.GetGore),
                            new[] { typeof(GoreType), typeof(bool), typeof(bool), typeof(bool), typeof(EnemyIdentifier), typeof(bool) }),
                        postfix: new HarmonyMethod(AccessTools.Method(typeof(DevGoreCommands), nameof(GetGorePostfix))));
                }
                if (args.Length > 0 && args[0] == "clear")
                {
                    Recent.Clear();
                }
                return new
                {
                    goreOn = MonoSingleton<BloodsplatterManager>.Instance?.goreOn,
                    made = Recent.Count,
                    recent = Recent.Skip(System.Math.Max(0, Recent.Count - 12)).Select(r => new
                    {
                        r.Kind,
                        r.Enemy,
                        age = Time.frameCount - r.Frame,
                        under = r.Gore != null && r.Gore.transform.parent != null ? Dump.PathOf(r.Gore.transform.parent) : null,
                        on = r.Gore != null && r.Gore.activeInHierarchy,
                        playing = r.Gore != null && r.Gore.TryGetComponent(out Bloodsplatter b) && b.part != null ? b.part.isPlaying + " " + b.part.particleCount : null,
                        layer = r.Gore != null ? LayerMask.LayerToName(r.Gore.layer) : null,
                    }).ToArray(),
                };
            });
        }

        private static readonly AccessTools.FieldRef<EnemyIdentifier, int> Blessings = AccessTools.FieldRefAccess<EnemyIdentifier, int>("blessings");

        /// <summary>blessed: every switched-on enemy an Idol protects (and how many blessings it holds), and each Idol's target.</summary>
        public static object Blessed()
        {
            return new
            {
                enemies = Object.FindObjectsByType<EnemyIdentifier>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                    .Where(e => e.blessed || Blessings(e) != 0)
                    .Select(e => $"{e.name}: blessed {e.blessed}, blessings {Blessings(e)}, dead {e.dead}, glows {e.blessingGlows.Count}")
                    .ToArray(),
                idols = Object.FindObjectsByType<Idol>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .Where(i => i.gameObject.scene.IsValid())
                    .Select(i => $"{Dump.PathOf(i.transform)}: on {i.isActiveAndEnabled}, target {(i.target != null ? i.target.name : "-")}, at {V(i.transform.position)}")
                    .ToArray(),
            };
        }

        private static Harmony harmony;

        private static readonly System.Collections.Generic.List<Made> Recent = new System.Collections.Generic.List<Made>();

        private sealed class Made
        {
            public GameObject Gore;
            public string Kind;
            public string Enemy;
            public int Frame;
        }

        private static void GetGorePostfix(GameObject __result, GoreType got, bool isUnderwater, bool isSandified, bool isBlessed, EnemyIdentifier eid)
        {
            if (Recent.Count > 200)
            {
                Recent.RemoveRange(0, 100);
            }
            Recent.Add(new Made
            {
                Gore = __result,
                Kind = got + (isUnderwater ? " underwater" : "") + (isSandified ? " sand" : "") + (isBlessed ? " blessed" : ""),
                Enemy = eid != null ? eid.name : null,
                Frame = Time.frameCount,
            });
        }
    }
}
