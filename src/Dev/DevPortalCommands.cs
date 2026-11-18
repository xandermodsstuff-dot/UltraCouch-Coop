using System;
using System.Collections.Generic;
using System.Linq;
using ULTRAKILL.Portal;
using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>Test bridge commands for portals and mirrors (Fraud), and a level survey by component type.</summary>
    internal static class DevPortalCommands
    {
        private static GameObject testPortal;

        /// <summary>The level's portals, switched-on ones first, in a stable order (so an index means the same portal).</summary>
        private static Portal[] Portals(bool all)
        {
            return Resources.FindObjectsOfTypeAll<Portal>()
                .Where(p => p.gameObject.scene.IsValid() && (all || p.isActiveAndEnabled))
                .OrderByDescending(p => p.isActiveAndEnabled)
                .ThenBy(p => Dump.PathOf(p.transform), StringComparer.Ordinal)
                .ToArray();
        }

        private static string V(Vector3 v)
        {
            return v.ToString("F1");
        }

        public static void Register()
        {
            DevBridge.Register("portals", args =>
            {
                // portals [all]: the switched-on portals (or all of them), with each side's centre and facing.
                Portal[] portals = Portals(args.Length > 0 && args[0] == "all");
                return portals.Select((p, i) => new
                {
                    index = i,
                    path = Dump.PathOf(p.transform),
                    on = p.isActiveAndEnabled,
                    entry = p.entry != null ? V(p.entry.position) + " fwd " + V(p.entry.forward) : null,
                    exit = p.exit != null ? V(p.exit.position) + " fwd " + V(p.exit.forward) : null,
                    p.mirror,
                    render = p.renderSettings.ToString(),
                    fog = p.enableOverrideFog ? $"enter {(p.useFogEnter ? p.overrideFogStartEnter + "-" + p.overrideFogEndEnter : "off")}, exit {(p.useFogExit ? p.overrideFogStartExit + "-" + p.overrideFogEndExit : "off")}" : null,
                    sky = p.overrideSkyboxEnter != null || p.overrideSkyboxExit != null ? $"{p.overrideSkyboxEnter?.name} / {p.overrideSkyboxExit?.name}" : null,
                    travel = p.entryTravelFlags + " / " + p.exitTravelFlags,
                    events = (p.onEntryTravel?.GetPersistentEventCount() ?? 0) + (p.onExitTravel?.GetPersistentEventCount() ?? 0),
                    p.updateLimboSkybox,
                    p.supportInfiniteRecursion,
                }).ToArray();
            });
            DevBridge.Register("portallights", args =>
            {
                // portallights [on|off]: each player's portal lights; on/off binds them per camera (the fix) or not.
                if (args.Length > 0)
                {
                    SplitPortals.BindLights = args[0] == "on";
                }
                return SplitPortals.DescribeLights();
            });
            DevBridge.Register("portalstains", args =>
            {
                // portalstains on|off: bind each player's stain pictures for their portal views (the red tint fix).
                SplitPortals.BindStains = args[0] == "on";
                return SplitPortals.BindStains;
            });
            DevBridge.Register("portalview", args =>
            {
                // portalview <player> <index> [entry|exit] [metres]: stands a player that far in front of a portal side
                // (negative: behind it), on the floor below, facing it.
                PlayerRig rig = SplitSession.Current?.Rigs[int.Parse(args[0]) - 1] ?? throw new InvalidOperationException("not split");
                Portal portal = Portals(false)[int.Parse(args[1])];
                bool exit = args.Length > 2 && args[2] == "exit";
                float distance = args.Length > 3 ? float.Parse(args[3]) : 4f;
                Transform side = exit ? portal.exit : portal.entry;
                Vector3 centre = side.position;
                Vector3 forward = Vector3.ProjectOnPlane(side.forward, Vector3.up);
                if (forward.sqrMagnitude < 0.01f)
                {
                    forward = side.forward;
                }
                forward.Normalize();
                Vector3 spot = centre + forward * distance;
                if (Physics.Raycast(spot + Vector3.up * 1f, Vector3.down, out RaycastHit hit, 30f, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore))
                {
                    spot = hit.point + Vector3.up * 1.5f;
                }
                Vector3 look = centre - spot;
                float yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
                rig.Movement.rb.velocity = Vector3.zero;
                rig.Movement.rb.position = spot;
                rig.Movement.transform.position = spot;
                rig.CameraController.ResetCamera(yaw);
                rig.Movement.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                rig.MainCamera.transform.localRotation = Quaternion.identity;
                return new { at = V(spot), yaw, portal = Dump.PathOf(portal.transform), side = exit ? "exit" : "entry", centre = V(centre) };
            });
            DevBridge.Register("portalstate", args => SplitPortals.Describe());
            DevBridge.Register("theatre", args => SplitTheatreSky.Describe());
            DevBridge.Register("portalminarea", args =>
            {
                // portalminarea [pixels|auto]: the smallest portal (on-screen pixels) that gets its own view, both
                // players'; auto is the mod's own limit (a share of each picture).
                SplitPortals.DevKeepGameMinArea = args.Length > 0 && args[0] != "auto";
                if (args.Length > 0 && args[0] == "auto")
                {
                    return "auto";
                }
                for (int slot = 0; slot < 2; slot++)
                {
                    PortalRenderV2 render = SplitPortals.RenderOf(slot);
                    if (render != null && args.Length > 0)
                    {
                        render.minPortalPixelArea = float.Parse(args[0]);
                    }
                }
                return SplitPortals.RenderOf(0)?.minPortalPixelArea;
            });
            DevBridge.Register("portalocclusion", args =>
            {
                // portalocclusion on|off: the portal renderers' occlusion pass (both players'), for frame timing.
                bool on = args.Length > 0 && args[0] == "on";
                for (int slot = 0; slot < 2; slot++)
                {
                    PortalRenderV2 render = SplitPortals.RenderOf(slot);
                    if (render != null)
                    {
                        render.doOcclusionPass = on;
                    }
                }
                return on;
            });
            DevBridge.Register("portalp2", args =>
            {
                // portalp2 on|off: player 2's portal handling (drawing and walking through), for before/after checks.
                SplitPortals.DevOff = args.Length > 0 && args[0] == "off";
                return SplitPortals.DevOff ? "player 2's portals off (as before the Fraud work)" : "player 2's portals on";
            });
            DevBridge.Register("testportal", args =>
            {
                // testportal <x y z yaw> <x y z yaw> [width height] | off: a portal pair made for tests. A side is seen
                // from behind its yaw (degrees) and walked into along it; you come out of the second side moving against
                // its yaw. (8-1's hallway: testportal 0.75 -6 312 0 0.75 -6 322 180 2.8 6, walking +z from z 307.)
                UnityEngine.Object.Destroy(testPortal);
                if (args[0] == "off")
                {
                    return "removed";
                }
                float[] n = args.Select(float.Parse).ToArray();
                testPortal = new GameObject("Splitscreen test portal");
                testPortal.SetActive(false);
                Portal portal = testPortal.AddComponent<Portal>();
                portal.shape = new ULTRAKILL.Portal.Geometry.PlaneShape { width = n.Length > 8 ? n[8] : 3f, height = n.Length > 9 ? n[9] : 4f };
                portal.entry = new GameObject("Entry").transform;
                portal.entry.SetParent(testPortal.transform, false);
                portal.entry.SetPositionAndRotation(new Vector3(n[0], n[1], n[2]), Quaternion.Euler(0f, n[3], 0f));
                portal.exit = new GameObject("Exit").transform;
                portal.exit.SetParent(testPortal.transform, false);
                portal.exit.SetPositionAndRotation(new Vector3(n[4], n[5], n[6]), Quaternion.Euler(0f, n[7], 0f));
                testPortal.SetActive(true);
                return new { entry = V(portal.entry.position), exit = V(portal.exit.position) };
            });
            DevBridge.Register("survey", args =>
            {
                // survey <Type> [Type...]: how many objects in the level have each component (switched on / all).
                Dictionary<string, string> counts = new Dictionary<string, string>();
                foreach (string name in args)
                {
                    Type type = typeof(NewMovement).Assembly.GetType(name) ?? typeof(NewMovement).Assembly.GetTypes().FirstOrDefault(t => t.Name == name)
                        ?? Type.GetType("UnityEngine." + name + ", UnityEngine.CoreModule");
                    if (type == null)
                    {
                        counts[name] = "no such type";
                        continue;
                    }
                    Component[] found = Resources.FindObjectsOfTypeAll(type).OfType<Component>().Where(c => c.gameObject.scene.IsValid()).ToArray();
                    int on = found.Count(c => c.gameObject.activeInHierarchy);
                    string example = found.Length > 0 ? Dump.PathOf(found.OrderByDescending(c => c.gameObject.activeInHierarchy).First().transform) : "";
                    counts[name] = $"{on}/{found.Length} {example}";
                }
                return counts;
            });
        }
    }
}
