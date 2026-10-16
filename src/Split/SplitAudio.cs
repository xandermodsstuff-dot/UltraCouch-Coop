using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Sound for two players (PLAN.md 3.13). Unity allows one audio listener, and it's player 1's. The game has its own
    /// mixer (<c>VirtualAudioManager</c>), which works out each sound's left and right volume from where "the
    /// listener" is and already adds several listening points together (for sounds heard through portals); the game
    /// only runs it in levels with portals. In split-screen it always runs, and player 2's head is added as a second
    /// listening point, so each sound is heard about as loud as the nearer player would hear it, panned by that
    /// player's facing. (Sounds the game plays without its mixer, a few ambient loops, still follow player 1.)
    /// A downed player's half shows their partner's view, so their head stops counting: with player 1 down the
    /// sounds are heard from player 2 alone. A full-screen view (cutscene, level end) hears from player 1 only.
    /// </summary>
    internal static class SplitAudio
    {
        private static Transform[] ears = new Transform[2];
        private static int listeningFrame = -1;
        private static int listening;

        /// <summary>Sounds that got a second listening point this frame, for the test bridge.</summary>
        public static int SecondOutputs { get; private set; }

        /// <summary>Sounds whose listening point was moved to player 2 (player 1 down), for the test bridge.</summary>
        public static int MovedOutputs { get; private set; }

        public static void End()
        {
            ears = new Transform[2];
            listeningFrame = -1;
            SecondOutputs = 0;
            MovedOutputs = 0;
        }

        /// <summary>Which players' heads count: a bit mask, or 0 when split-screen isn't running.</summary>
        public static int Listening()
        {
            // Asked once per sound per frame: worked out once a frame.
            if (listeningFrame != Time.frameCount)
            {
                listeningFrame = Time.frameCount;
                listening = FindListening();
            }
            return listening;
        }

        private static int FindListening()
        {
            SplitSession session = SplitSession.Current;
            if (!PlayerContext.Active || session == null)
            {
                return 0;
            }
            if (SplitView.FullScreenSlot >= 0)
            {
                return 1 << SplitView.FullScreenSlot;
            }
            int mask = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                NewMovement nm = session.Rigs[slot]?.Movement;
                if (nm != null && !nm.dead)
                {
                    mask |= 1 << slot;
                }
            }
            // Both down: the death screen, heard as the game does (player 1's listener).
            return mask == 0 ? 1 << PlayerContext.P1 : mask;
        }

        /// <summary>The player whose head the game's own listener stands for: player 1, or player 2 while player 1 is down.</summary>
        public static int MainSlot()
        {
            int listening = Listening();
            return (listening & (1 << PlayerContext.P1)) == 0 && (listening & (1 << PlayerContext.P2)) != 0 ? PlayerContext.P2 : PlayerContext.P1;
        }

        /// <summary>Where a player's ears are (their camera, where the game keeps its listener).</summary>
        public static Transform Ears(int slot)
        {
            Transform ear = ears[slot];
            if (ear == null)
            {
                PlayerRig rig = SplitSession.Current?.Rigs[slot];
                AudioListener listener = rig?.Root != null ? rig.Root.GetComponentInChildren<AudioListener>(true) : null;
                ear = listener != null ? listener.transform : rig?.MainCamera?.transform;
                ears[slot] = ear;
            }
            return ear;
        }

        public static void CountSecond()
        {
            SecondOutputs++;
        }

        public static void CountMoved()
        {
            MovedOutputs++;
        }

        /// <summary>For the test bridge: whose ears count and where they are.</summary>
        public static object Describe()
        {
            return new
            {
                listening = Listening(),
                main = MainSlot() + 1,
                ears = new[] { Ears(0)?.position.ToString("F1"), Ears(1)?.position.ToString("F1") },
                gameListener = MonoSingleton<VirtualAudioManager>.TryGetInstance(out VirtualAudioManager mixer) && mixer.GetAudioListener() is AudioListener heard
                    ? Dump.PathOf(heard.transform) + " " + heard.transform.position.ToString("F1") : null,
                secondOutputs = SecondOutputs,
                movedOutputs = MovedOutputs,
            };
        }
    }
}
