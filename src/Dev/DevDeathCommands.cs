using System;
using System.Linq;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>Test bridge commands for death and revive.</summary>
    internal static class DevDeathCommands
    {
        private static GameObject testZone;

        public static void Register()
        {
            DevBridge.Register("death", args =>
            {
                // death: who's down, the revive meter, the death screen, what each half shows.
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                return new
                {
                    down = SplitDeath.DownSlot + 1,
                    meter = SplitDeath.Meter,
                    cost = SplitDeath.ReviveCost,
                    timeLeft = SplitDeath.TimeLeft,
                    waiting = SplitDeath.WaitingForCheckpoint,
                    checkpointRevives = SplitDeath.CheckpointRevives,
                    bothDown = SplitDeath.BothDown,
                    revives = SplitDeath.Revives,
                    baseline = PlayerContext.Baseline + 1,
                    timeScale = Time.timeScale,
                    controlPitch = MonoSingleton<TimeController>.Instance.controlPitch,
                    deathScreen = session.Rigs.Any(r => r.Movement.deathSequence != null && r.Movement.deathSequence.gameObject.activeInHierarchy),
                    players = session.Rigs.Select(r => new
                    {
                        player = r.Slot + 1,
                        r.Movement.dead,
                        r.Movement.hp,
                        r.Movement.activated,
                        position = r.Movement.transform.position.ToString("F1"),
                        // Which player's finished picture this half shows.
                        shows = ShownPlayer(session, r),
                        cameraOn = r.CameraController.enabled,
                    }).ToArray(),
                    hud = ReviveHud.Describe(),
                };
            });
            DevBridge.Register("blood", args =>
            {
                // blood <player> <hp>: a splatter of blood worth <hp> right where a player stands (as an enemy hit
                // next to them would spray).
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                PlayerRig rig = session.Rigs[int.Parse(args[0]) - 1];
                // Gore comes out of the game's hidden pool; like an enemy's, it's placed and taken out of the pool.
                GameObject gore = MonoSingleton<BloodsplatterManager>.Instance.GetGore(GoreType.Head);
                Bloodsplatter splatter = gore.GetComponent<Bloodsplatter>() ?? throw new InvalidOperationException("gore has no blood");
                splatter.hpAmount = int.Parse(args[1]);
                gore.transform.position = rig.Movement.transform.position;
                gore.transform.SetParent(null, true);
                splatter.GetReady();
                return new { at = gore.transform.position.ToString("F1"), splatter.hpAmount };
            });
            DevBridge.Register("revive", args =>
            {
                // revive <player>: revives a downed player now, next to their partner.
                SplitDeath.Revive(int.Parse(args[0]) - 1);
                return SplitDeath.DownSlot + 1;
            });
            DevBridge.Register("deathzone", args =>
            {
                // deathzone <player> | deathzone off: an instant-kill zone (like a pit or a saw) where a player stands.
                UnityEngine.Object.Destroy(testZone);
                if (args[0] == "off")
                {
                    return "removed";
                }
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                PlayerRig rig = session.Rigs[int.Parse(args[0]) - 1];
                testZone = new GameObject("Splitscreen test death zone");
                testZone.SetActive(false);
                testZone.transform.position = rig.Movement.transform.position;
                BoxCollider box = testZone.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.size = Vector3.one * 2f;
                testZone.AddComponent<DeathZone>();
                testZone.SetActive(true);
                return testZone.transform.position.ToString("F1");
            });
            DevBridge.Register("spot", args =>
            {
                // spot <player>: where that player would be revived next to the other, and why other spots were skipped.
                SplitSession session = SplitSession.Current ?? throw new InvalidOperationException("not split");
                PlayerRig rig = session.Rigs[int.Parse(args[0]) - 1];
                System.Collections.Generic.List<string> why = new System.Collections.Generic.List<string>();
                Vector3 spot = SplitDeath.SpotBeside(session.Rigs[1 - rig.Slot], rig, why);
                return new { spot = spot.ToString("F1"), partner = session.Rigs[1 - rig.Slot].Movement.transform.position.ToString("F1"), skipped = why };
            });
            DevBridge.Register("restart", args =>
            {
                // restart: what "press R" does (StatsManager.Restart: the last checkpoint, or the level from the start).
                MonoSingleton<StatsManager>.Instance.Restart();
                return MonoSingleton<StatsManager>.Instance.currentCheckPoint != null ? "checkpoint" : "level";
            });
        }

        private static int ShownPlayer(SplitSession session, PlayerRig rig)
        {
            MeshRenderer quad = rig.VirtualCamera.GetComponentInChildren<MeshRenderer>(true);
            foreach (PlayerRig other in session.Rigs)
            {
                if (quad != null && other.Renderer != null && quad.sharedMaterial == other.Renderer.postProcessV2_VSRM)
                {
                    return other.Slot + 1;
                }
            }
            return 0;
        }
    }
}
