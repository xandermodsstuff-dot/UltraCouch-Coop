using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Death and the blood revive (PLAN.md 3.10).
    /// <list type="bullet">
    /// <item>A player who dies while the other lives goes <b>down</b>: no death screen, no slowdown, no "press R".
    /// Their body stays where it fell, and their half shows the living player's picture with "DOWN" and the revive
    /// meter (<see cref="ReviveHud"/>).</item>
    /// <item>The living player has <see cref="ReviveWindow"/> seconds to fill the meter with the blood they collect,
    /// counted from the blood's own amount (even at full health, whatever the difficulty or assists). At
    /// <see cref="ReviveCost"/> (a split-screen option) the downed player gets up next to them at full health.</item>
    /// <item>If time runs out, the downed player comes back next to their partner at the next checkpoint the
    /// partner takes (a checkpoint taken during the window brings them back too). The Cyber Grind's checkpoint is
    /// its next wave; the Sandbox has none, so there they come back as time runs out.</item>
    /// <item>Both down: the game's own death screen; either player's restart button restarts from the last
    /// checkpoint with both players up (or the level from the start, as the game does with no checkpoint).</item>
    /// </list>
    /// While player 1 is down, shared code (the level's scripts) acts for player 2, the one still playing.
    /// </summary>
    internal static class SplitDeath
    {
        /// <summary>Seconds the living player has to collect the blood (game time: a pause stops it).</summary>
        public const float ReviveWindow = 15f;

        /// <summary>Blood that brings a downed player back (the "BLOOD TO REVIVE" option, 200 by default).</summary>
        public static float ReviveCost => SplitOptions.ReviveBlood;

        /// <summary>The downed player, or -1 when nobody is down (or both are).</summary>
        public static int DownSlot { get; private set; } = Owners.None;

        /// <summary>Blood collected toward the revive.</summary>
        public static float Meter { get; private set; }

        /// <summary>Seconds left to collect the blood.</summary>
        public static float TimeLeft { get; private set; }

        /// <summary>The time ran out: the downed player comes back at the next checkpoint instead.</summary>
        public static bool WaitingForCheckpoint { get; private set; }

        public static int Revives { get; private set; }

        public static int CheckpointRevives { get; private set; }

        private static SplitSession session;
        private static GameObject hiddenCrosshair;
        private static int restartFrame = -1;
        private static int shownSeconds = -1;
        private static bool checkpointTaken;

        public static bool BothDown => session != null && session.P1.Movement != null && session.P2.Movement != null
            && session.P1.Movement.dead && session.P2.Movement.dead;

        public static void Begin(SplitSession current)
        {
            session = current;
            ClearDown();
            Revives = 0;
            CheckpointRevives = 0;
            ReviveHud.Begin(current);
        }

        public static void End()
        {
            ReviveHud.End();
            session = null;
            ClearDown();
            hiddenCrosshair = null;
        }

        /// <summary>
        /// Who shared code acts for outside the pause menu: player 1, unless player 1 is down and player 2 still
        /// playing. Then the level's scripts ("is the player alive?", "where is the player?") look at player 2.
        /// </summary>
        public static int LivingBaseline()
        {
            return session != null && DownSlot == PlayerContext.P1 ? PlayerContext.P2 : PlayerContext.P1;
        }

        /// <summary>
        /// Start of each frame, outside any game code: the revive clock (and a revive it calls for), then a baseline
        /// change from a death or revive.
        /// </summary>
        public static void Tick()
        {
            if (session == null)
            {
                return;
            }
            CountDown();
            if (SplitMenu.Owner >= 0)
            {
                return;
            }
            int baseline = LivingBaseline();
            if (PlayerContext.Baseline != baseline)
            {
                PlayerContext.SetBaseline(baseline);
            }
        }

        /// <summary>A player's health just reached 0 (NewMovement.GetHurt, as that player).</summary>
        public static void Died(int slot)
        {
            if (session == null || slot < 0)
            {
                return;
            }
            PlayerRig rig = session.Rigs[slot];
            PlayerRig other = session.Rigs[1 - slot];
            if (other.Movement != null && !other.Movement.dead)
            {
                GoDown(rig);
            }
            else
            {
                AllDown(rig);
            }
        }

        private static void GoDown(PlayerRig rig)
        {
            // The game started its death sequence (the full-screen death screen, slowed sound); switching it off
            // puts the sound, the screen effect and the shared death screen back.
            GameObject sequence = rig.Movement.deathSequence != null ? rig.Movement.deathSequence.gameObject : null;
            if (sequence != null && sequence.activeSelf)
            {
                sequence.SetActive(false);
            }
            MonoSingleton<TimeController>.Instance.controlPitch = true;
            ClearDown();
            DownSlot = rig.Slot;
            TimeLeft = ReviveWindow;
            ShowPartnerView(rig, true);
            ReviveHud.Refresh();
            Plugin.Log.LogInfo($"Death: player {rig.Slot + 1} is down; {ReviveCost:F0} blood in {ReviveWindow:F0} s revives them");
        }

        /// <summary>The second player died: the game's own death screen runs, for both halves.</summary>
        private static void AllDown(PlayerRig lastToDie)
        {
            int down = DownSlot;
            ClearDown();
            if (down >= 0)
            {
                ShowPartnerView(session.Rigs[down], false);
            }
            foreach (PlayerRig rig in session.Rigs)
            {
                rig.Renderer?.DeathEffect(true);
            }
            ReviveHud.Refresh();
            Plugin.Log.LogInfo($"Death: both players are down (player {lastToDie.Slot + 1} last); restart to go on");
        }

        /// <summary>
        /// A player collected blood worth <paramref name="amount"/> health (before the game's own healing rules).
        /// While their partner is down, it fills the revive meter.
        /// </summary>
        public static void BloodCollected(int slot, float amount)
        {
            if (session == null || slot < 0 || DownSlot < 0 || slot == DownSlot || amount <= 0f || WaitingForCheckpoint || session.Rigs[slot].Movement.dead)
            {
                return;
            }
            Meter = Mathf.Min(ReviveCost, Meter + amount);
            ReviveHud.Refresh();
            if (Meter >= ReviveCost)
            {
                Revive(DownSlot);
            }
        }

        /// <summary>For the test bridge and stage 8: revive a downed player now, next to their partner.</summary>
        public static void Revive(int slot)
        {
            if (session == null || slot < 0 || !session.Rigs[slot].Movement.dead)
            {
                return;
            }
            PlayerRig rig = session.Rigs[slot];
            PlayerRig partner = session.Rigs[1 - slot];
            Vector3 spot = SpotBeside(partner, rig);
            float yaw = partner.MainCamera.transform.eulerAngles.y;
            StandUp(rig, spot, yaw, partner.Movement.rb.GetGravityVector(), false);
            SplitRooms.MovedNextTo(slot, partner.Slot);
            ClearDown();
            Revives++;
            ShowPartnerView(rig, false);
            ReviveHud.Refresh();
            Plugin.Log.LogInfo($"Death: player {slot + 1} revived next to player {partner.Slot + 1}");
        }

        /// <summary>
        /// A checkpoint restart (or the pause menu's "checkpoint") put player 1 back at the checkpoint; player 2
        /// comes back beside them, alive, at full health, with their style meter reset.
        /// </summary>
        public static void CheckpointRestart(CheckPoint checkpoint)
        {
            if (session == null)
            {
                return;
            }
            PlayerRig p1 = session.P1;
            PlayerRig p2 = session.P2;
            int down = DownSlot;
            ClearDown();
            if (down >= 0)
            {
                ShowPartnerView(session.Rigs[down], false);
            }
            // Player 1 is at the checkpoint unless the checkpoint had no rooms to reset (the game leaves them far away).
            Vector3 spot = p1.Movement.transform.position.y > -900f ? SpotBeside(p1, p2) : checkpoint.transform.position + checkpoint.transform.up * 1.25f;
            float yaw = p1.MainCamera.transform.eulerAngles.y;
            StandUp(p2, spot, yaw, checkpoint.gravity, true);
            foreach (PlayerRig rig in session.Rigs)
            {
                rig.Renderer?.DeathEffect(false);
            }
            SplitShaderGlobals.ClearDeath();
            ReviveHud.Refresh();
            Plugin.Log.LogInfo("Death: checkpoint restart, both players up");
        }

        /// <summary>
        /// A checkpoint was taken (by the living player, or by a level script). A downed player comes back next to
        /// their partner at the start of the next frame, once the checkpoint has done its work.
        /// </summary>
        public static void CheckpointTaken(CheckPoint checkpoint)
        {
            ComeBackSoon(checkpoint.name + " taken");
        }

        /// <summary>
        /// Something that counts as a checkpoint happened (a checkpoint, a new Cyber Grind wave): a downed player
        /// comes back next to their partner at the start of the next frame.
        /// </summary>
        public static void ComeBackSoon(string why)
        {
            if (session == null || DownSlot < 0)
            {
                return;
            }
            checkpointTaken = true;
            Plugin.Log.LogInfo($"Death: {why}; player {DownSlot + 1} comes back");
        }

        /// <summary>For the test bridge: sets the seconds left to collect the blood.</summary>
        public static void SetTimeLeft(float seconds)
        {
            if (DownSlot >= 0 && !WaitingForCheckpoint)
            {
                TimeLeft = seconds;
            }
        }

        /// <summary>The revive clock, once a frame while a player is down (it stands still while the game is paused).</summary>
        private static void CountDown()
        {
            if (DownSlot < 0)
            {
                return;
            }
            if (checkpointTaken)
            {
                checkpointTaken = false;
                Revive(DownSlot);
                CheckpointRevives++;
                return;
            }
            if (WaitingForCheckpoint)
            {
                return;
            }
            // The option may have been lowered while the meter was filling.
            if (Meter >= ReviveCost)
            {
                Revive(DownSlot);
                return;
            }
            TimeLeft = Mathf.Max(0f, TimeLeft - Time.deltaTime);
            ReviveHud.UpdateClock();
            if (TimeLeft <= 0f && SplitRunner.InSandbox)
            {
                // The Sandbox has no checkpoints to come back at: back next to the partner straight away.
                Plugin.Log.LogInfo($"Death: out of time in the Sandbox; player {DownSlot + 1} comes back now");
                Revive(DownSlot);
                return;
            }
            if (TimeLeft <= 0f)
            {
                WaitingForCheckpoint = true;
                Meter = 0f;
                ReviveHud.Refresh();
                Plugin.Log.LogInfo($"Death: out of time; player {DownSlot + 1} comes back at the next checkpoint");
                return;
            }
            int seconds = Mathf.CeilToInt(TimeLeft);
            if (seconds != shownSeconds)
            {
                shownSeconds = seconds;
                ReviveHud.Refresh();
            }
        }

        private static void ClearDown()
        {
            DownSlot = Owners.None;
            Meter = 0f;
            TimeLeft = 0f;
            WaitingForCheckpoint = false;
            checkpointTaken = false;
            shownSeconds = -1;
        }

        /// <summary>Both down: player 2's restart button restarts too (player 1's is the game's own check).</summary>
        public static void CheckPlayer2Restart(StatsManager stats)
        {
            if (session == null || !BothDown || restartFrame == Time.frameCount || MonoSingleton<OptionsManager>.Instance.paused)
            {
                return;
            }
            InputManager input = session.P2.Input;
            if (input != null && input.InputSource != null && input.InputSource.Fire1.WasPerformedThisFrame)
            {
                restartFrame = Time.frameCount;
                stats.Restart();
            }
        }

        /// <summary>The restart check's "is the player dead?": in split-screen, only when both players are.</summary>
        public static int HpForRestart(NewMovement player)
        {
            if (session == null || !PlayerContext.Active)
            {
                return player.hp;
            }
            return BothDown ? 0 : 1;
        }

        /// <summary>
        /// Brings a downed (or any) player back at <paramref name="spot"/>, as the game's checkpoint respawn does,
        /// as that player. A revive isn't a checkpoint restart: the level's style total and the shared power-up
        /// meter are left as they were.
        /// </summary>
        private static void StandUp(PlayerRig rig, Vector3 spot, float yaw, Vector3 gravity, bool fromCheckpoint)
        {
            NewMovement nm = rig.Movement;
            StatsManager stats = MonoSingleton<StatsManager>.Instance;
            int stylePoints = stats != null ? stats.stylePoints : 0;
            PowerUpMeter powerUp = MonoSingleton<PowerUpMeter>.Instance;
            float juice = powerUp != null ? powerUp.juice : 0f;
            int previous = PlayerContext.Enter(rig.Slot);
            try
            {
                nm.transform.SetPositionAndRotation(spot, Quaternion.Euler(0f, yaw, 0f));
                nm.rb.position = spot;
                nm.rb.rotation = Quaternion.Euler(0f, yaw, 0f);
                nm.rb.velocity = Vector3.zero;
                nm.rb.angularVelocity = Vector3.zero;
                // The camera and gravity reset the game's checkpoint respawn does.
                CameraController cc = nm.cc;
                nm.rb.SetCustomGravityMode(useCustomGravity: false);
                cc.gravityRotation = Quaternion.identity;
                cc.gravityVec = Physics.gravity.normalized;
                cc.rotationOffset = Quaternion.identity;
                cc.transitionRotationZ = 0f;
                cc.transitionRotationZSmooth = 0f;
                cc.tiltRotationZ = 0f;
                cc.tiltRotationZSmooth = 0f;
                cc.ResetCamera(yaw);
                cc.ApplyRotations();
                nm.rb.SetCustomGravity(gravity);
                nm.rb.SetCustomGravityMode(useCustomGravity: true);
                nm.gc.heavyFall = false;
                cc.Transform(Matrix4x4.identity, gravity);
                if (!nm.enabled)
                {
                    nm.enabled = true;
                }
                nm.Respawn();
                nm.GetHealth(0, silent: true);
                cc.StopShake();
                // This mod's own call: a level script activating the player would bring the other along too.
                SplitCutscenes.OwnCalls++;
                try
                {
                    nm.ActivatePlayer();
                }
                finally
                {
                    SplitCutscenes.OwnCalls--;
                }
                if (fromCheckpoint)
                {
                    StyleHUD style = MonoSingleton<StyleHUD>.Instance;
                    style?.ComboOver();
                    style?.ResetAllFreshness();
                    FistControl fist = MonoSingleton<FistControl>.Instance;
                    if (fist != null)
                    {
                        fist.fistCooldown = 0f;
                    }
                }
            }
            finally
            {
                PlayerContext.Exit(previous);
            }
            // A revive costs no style; at a checkpoint, the checkpoint set the total and player 1's respawn took its cut.
            if (stats != null)
            {
                stats.stylePoints = stylePoints;
            }
            if (powerUp != null)
            {
                powerUp.juice = juice;
            }
        }

        /// <summary>
        /// A free spot about 2 m from <paramref name="partner"/> for <paramref name="rig"/>'s body: room for their
        /// capsule, ground under it, and no wall in between. The partner's own spot if there's none.
        /// </summary>
        public static Vector3 SpotBeside(PlayerRig partner, PlayerRig rig, System.Collections.Generic.List<string> why = null)
        {
            // A restart has just moved the players and rebuilt rooms; let physics see them before asking it.
            Physics.SyncTransforms();
            why = why ?? new System.Collections.Generic.List<string>();
            Vector3 origin = partner.Movement.transform.position;
            Vector3 forward = Vector3.ProjectOnPlane(partner.MainCamera.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f)
            {
                forward = partner.Movement.transform.forward;
            }
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            LayerMask environment = LayerMaskDefaults.Get(LMD.Environment);
            CapsuleCollider capsule = rig.Movement.playerCollider;
            float radius = capsule != null ? capsule.radius * Mathf.Abs(rig.Movement.transform.lossyScale.x) : 0.5f;
            float half = capsule != null ? Mathf.Max(radius, capsule.height * 0.5f * Mathf.Abs(rig.Movement.transform.lossyScale.y)) : 1.25f;
            Vector3 center = capsule != null ? capsule.center : Vector3.zero;
            foreach (Vector3 direction in new[] { right, -right, -forward, forward, (right - forward).normalized, (-right - forward).normalized })
            {
                Vector3 spot = origin + direction * 2f;
                Vector3 middle = spot + center;
                if (Physics.Linecast(origin + Vector3.up * 0.5f, spot + Vector3.up * 0.5f, out RaycastHit wall, environment, QueryTriggerInteraction.Ignore))
                {
                    why?.Add($"{direction:F1}: wall {wall.collider.name}");
                    continue;
                }
                // Room for the body, from a little above the feet (the partner may be a few centimetres low, mid-step).
                if (Physics.CheckCapsule(middle + Vector3.up * (half - radius), middle - Vector3.up * (half - radius - 0.4f), radius * 0.9f, environment, QueryTriggerInteraction.Ignore))
                {
                    why?.Add($"{direction:F1}: no room (radius {radius:F2}, half {half:F2}, center {center:F2})");
                    continue;
                }
                if (!Physics.Raycast(middle, Vector3.down, half + 2f, environment, QueryTriggerInteraction.Ignore))
                {
                    why?.Add($"{direction:F1}: no ground");
                    continue;
                }
                return spot;
            }
            Plugin.Log.LogInfo($"Death: no free spot beside player {partner.Slot + 1} at {origin:F1} ({string.Join("; ", why)}); using theirs");
            return origin;
        }

        /// <summary>
        /// The downed player's half shows their partner's finished picture (their screen quad draws the partner's
        /// screen material) and hides their own crosshair; switching back undoes it.
        /// </summary>
        private static void ShowPartnerView(PlayerRig rig, bool down)
        {
            PlayerRig partner = session.Rigs[1 - rig.Slot];
            MeshRenderer quad = rig.VirtualCamera != null ? rig.VirtualCamera.GetComponentInChildren<MeshRenderer>(true) : null;
            if (quad != null && rig.Renderer != null && partner.Renderer != null)
            {
                quad.sharedMaterial = down ? partner.Renderer.postProcessV2_VSRM : rig.Renderer.postProcessV2_VSRM;
            }
            Transform crosshair = session.Overlay?.Roots[rig.Slot]?.transform.Find("Half/Crosshair Filler");
            if (down && crosshair != null && crosshair.gameObject.activeSelf)
            {
                crosshair.gameObject.SetActive(false);
                hiddenCrosshair = crosshair.gameObject;
            }
            else if (!down && hiddenCrosshair != null)
            {
                hiddenCrosshair.SetActive(true);
                hiddenCrosshair = null;
            }
            SplitShaderGlobals.SetViewer(rig.Slot, down ? partner.Slot : rig.Slot);
        }
    }
}
