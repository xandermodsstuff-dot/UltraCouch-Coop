using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// Level messages, tutorial messages, subtitles, boss health bars, the level name and the level stats sit on the
    /// game's one full-screen overlay, centred on the whole screen, so in split-screen they sat across the dividing line
    /// (PLAN.md 3.4). Each player's half now shows its own copy of them, laid out as on a small screen; the
    /// originals keep doing their work, hidden.
    /// <para>The copies are passive: every frame they take the originals' text, colours, sizes, positions and
    /// what's shown, and when the originals gain or lose parts (a new subtitle line, a new boss bar) the copies are
    /// rebuilt.</para>
    /// <para>Each half draws them on "virtual screens" at least <see cref="MinWidth"/> x <see cref="MinHeight"/>
    /// overlay units, shrunk to fit, so the widest message still fits. Boss bars and the level name use the whole
    /// half. On a narrow half (side by side) the messages and subtitles at the bottom use the part right of the
    /// player's health and weapon panel, so they don't cover it. The hidden originals are laid out on a screen of
    /// the same size as their copies, so stretched pieces (boss bars) come out as wide as the half.</para>
    /// </summary>
    internal sealed class SharedHudMirror
    {
        private const float MinWidth = 860f;
        private const float MinHeight = 480f;

        /// <summary>How much of a narrow half's width (from the left) the health and weapon panel takes.</summary>
        private const float HudPanelWidth = 0.34f;

        /// <summary>Below this width-to-height ratio a half counts as narrow.</summary>
        private const float NarrowAspect = 1.2f;

        private sealed class Pair
        {
            public Transform Src;
            public Transform Dst;
            public RectTransform SrcRect;
            public RectTransform DstRect;
            public Graphic SrcGraphic;
            public Graphic DstGraphic;
            public Image SrcImage;
            public Image DstImage;
            public RawImage SrcRaw;
            public RawImage DstRaw;
            public TMP_Text SrcText;
            public TMP_Text DstText;
            public CanvasGroup SrcGroup;
            public CanvasGroup DstGroup;

            /// <summary>The index just past this part's own parts in its list (they follow it in order).</summary>
            public int End;

            /// <summary>Child counts when the parts last matched, so unchanged parts aren't counted again.</summary>
            public int SrcChildren = -1;
            public int DstChildren = -1;
        }

        /// <summary>A group of pieces that share a virtual screen on each half.</summary>
        private sealed class Zone
        {
            public string Name;
            public string[] Pieces;

            /// <summary>Kept clear of the health and weapon panel on a narrow half.</summary>
            public bool BesideHud;
            public RectTransform Holder;
            public readonly RectTransform[] Screens = new RectTransform[2];
        }

        private sealed class Piece
        {
            public Transform Source;
            public int SiblingIndex;
            public Zone Zone;
            public readonly GameObject[] Copies = new GameObject[2];
            public readonly List<Pair>[] Pairs = { new List<Pair>(), new List<Pair>() };
        }

        private readonly List<Piece> pieces = new List<Piece>();
        private readonly List<Zone> zones = new List<Zone>();
        private PlayerOverlay overlay;

        public int Rebuilds { get; private set; }

        public static SharedHudMirror Create(PlayerOverlay overlay)
        {
            SharedHudMirror mirror = new SharedHudMirror { overlay = overlay };
            mirror.zones.Add(new Zone { Name = "Bottom", Pieces = new[] { "MessageHud", "CutsceneSkipText", "Subtitles" }, BesideHud = true });
            mirror.zones.Add(new Zone { Name = "Main", Pieces = new[] { "Boss Healths", "Level Name Popup", "Navmesh Warning", "Level Stats Controller" } });
            Canvas shared = overlay.Shared;
            foreach (Zone zone in mirror.zones)
            {
                GameObject hidden = new GameObject("Splitscreen Hidden Shared HUD (" + zone.Name + ")", typeof(RectTransform));
                hidden.layer = shared.gameObject.layer;
                zone.Holder = (RectTransform)hidden.transform;
                zone.Holder.SetParent(shared.transform, false);
                zone.Holder.anchorMin = zone.Holder.anchorMax = zone.Holder.pivot = new Vector2(0.5f, 0.5f);
                zone.Holder.sizeDelta = ((RectTransform)shared.transform).rect.size;
                CanvasGroup group = hidden.AddComponent<CanvasGroup>();
                group.alpha = 0f;
                group.interactable = false;
                group.blocksRaycasts = false;
                for (int slot = 0; slot < 2; slot++)
                {
                    RectTransform half = overlay.Half(slot);
                    GameObject screen = new GameObject("Splitscreen Shared HUD (" + zone.Name + ")", typeof(RectTransform));
                    screen.layer = half.gameObject.layer;
                    RectTransform rt = (RectTransform)screen.transform;
                    rt.SetParent(half, false);
                    rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                    zone.Screens[slot] = rt;
                }
                foreach (string name in zone.Pieces)
                {
                    Transform source = shared.transform.Find(name);
                    if (source == null)
                    {
                        Plugin.Log.LogInfo($"Shared HUD: no '{name}' in this level");
                        continue;
                    }
                    mirror.pieces.Add(new Piece { Source = source, SiblingIndex = source.GetSiblingIndex(), Zone = zone });
                }
            }
            foreach (Piece piece in mirror.pieces)
            {
                // Laid out on a screen like its copies' (Fit sizes it).
                piece.Source.SetParent(piece.Zone.Holder, false);
            }
            mirror.Fit();
            foreach (Piece piece in mirror.pieces)
            {
                mirror.Build(piece);
            }
            return mirror;
        }

        /// <summary>
        /// Every frame: fit each half's virtual screens, then copy what the originals show. Parts under a hidden
        /// part are skipped (most of it is hidden most of the time: the level stats, old subtitle lines).
        /// </summary>
        public void Update()
        {
            this.Fit();
            foreach (Piece piece in this.pieces)
            {
                if (piece.Source == null)
                {
                    continue;
                }
                if (Changed(piece))
                {
                    this.Build(piece);
                    this.Rebuilds++;
                }
                for (int slot = 0; slot < 2; slot++)
                {
                    List<Pair> pairs = piece.Pairs[slot];
                    for (int i = 0; i < pairs.Count;)
                    {
                        i = Sync(pairs[i], slot) ? i + 1 : pairs[i].End;
                    }
                }
            }
        }

        /// <summary>Split-screen ending mid-level: the originals go back where they were, in their old order.</summary>
        public void End()
        {
            foreach (Piece piece in this.pieces)
            {
                if (piece.Source != null && this.overlay.Shared != null)
                {
                    piece.Source.SetParent(this.overlay.Shared.transform, false);
                }
                foreach (GameObject copy in piece.Copies)
                {
                    if (copy != null)
                    {
                        Object.Destroy(copy);
                    }
                }
            }
            foreach (Piece piece in this.pieces.OrderBy(p => p.SiblingIndex))
            {
                if (piece.Source != null && this.overlay.Shared != null)
                {
                    piece.Source.SetSiblingIndex(piece.SiblingIndex);
                }
            }
            this.pieces.Clear();
            foreach (Zone zone in this.zones)
            {
                if (zone.Holder != null)
                {
                    Object.Destroy(zone.Holder.gameObject);
                }
                foreach (RectTransform screen in zone.Screens)
                {
                    if (screen != null)
                    {
                        Object.Destroy(screen.gameObject);
                    }
                }
            }
            this.zones.Clear();
        }

        /// <summary>For the test bridge: each piece, whether it shows, and what its text says on each half.</summary>
        public object Describe()
        {
            List<object> list = new List<object>();
            foreach (Piece piece in this.pieces)
            {
                if (piece.Source == null)
                {
                    continue;
                }
                TMP_Text text = Shown(piece.Source);
                list.Add(new
                {
                    name = piece.Source.name,
                    zone = piece.Zone.Name,
                    sourceActive = piece.Source.gameObject.activeInHierarchy,
                    sourceText = text != null ? text.text : null,
                    halves = new[] { HalfText(piece, 0), HalfText(piece, 1) },
                    screens = new[] { TextRect(piece.Copies[0]), TextRect(piece.Copies[1]) },
                    bars = new[] { PartRect(piece.Copies[0]), PartRect(piece.Copies[1]) },
                    areas = new[] { AreaRect(piece.Zone.Screens[0]), AreaRect(piece.Zone.Screens[1]) },
                });
            }
            return new { rebuilds = this.Rebuilds, pieces = list };
        }

        /// <summary>The text that shows in a piece: the last active, enabled one (a subtitle line, not its template).</summary>
        private static TMP_Text Shown(Transform root)
        {
            TMP_Text shown = null;
            foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (text.isActiveAndEnabled && !string.IsNullOrEmpty(text.text))
                {
                    shown = text;
                }
            }
            return shown ?? root.GetComponentInChildren<TMP_Text>(true);
        }

        private static object HalfText(Piece piece, int slot)
        {
            GameObject copy = piece.Copies[slot];
            TMP_Text text = copy != null ? Shown(copy.transform) : null;
            return copy == null ? null : new { visible = copy.activeInHierarchy, text = text != null ? text.text : null, textShown = text != null && text.isActiveAndEnabled };
        }

        /// <summary>Where a copy's shown text sits on screen, in pixels.</summary>
        private static string TextRect(GameObject copy)
        {
            if (copy == null)
            {
                return null;
            }
            TMP_Text text = Shown(copy.transform);
            return AreaRect(text != null ? text.rectTransform : copy.transform as RectTransform);
        }

        /// <summary>Where the last shown part of a copy sits (a boss bar, a subtitle line), in pixels.</summary>
        private static string PartRect(GameObject copy)
        {
            if (copy == null)
            {
                return null;
            }
            RectTransform part = copy.transform as RectTransform;
            foreach (Transform child in copy.transform)
            {
                if (child.gameObject.activeInHierarchy && child is RectTransform rt)
                {
                    part = rt;
                }
            }
            return AreaRect(part);
        }

        private static string AreaRect(RectTransform rt)
        {
            if (rt == null)
            {
                return null;
            }
            Vector3[] corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            return $"{corners[0].x:F0},{corners[0].y:F0} - {corners[2].x:F0},{corners[2].y:F0}";
        }

        /// <summary>
        /// Each half's virtual screens: at least MinWidth x MinHeight overlay units, scaled to fill their area (the
        /// whole half, or on a narrow half the part right of the health and weapon panel).
        /// </summary>
        private void Fit()
        {
            foreach (Zone zone in this.zones)
            {
                for (int slot = 0; slot < 2; slot++)
                {
                    RectTransform screen = zone.Screens[slot];
                    RectTransform half = this.overlay.Half(slot);
                    if (screen == null || half == null)
                    {
                        continue;
                    }
                    Vector2 size = half.rect.size;
                    if (size.x <= 0f || size.y <= 0f)
                    {
                        continue;
                    }
                    Vector2 offset = Vector2.zero;
                    if (zone.BesideHud && size.x / size.y < NarrowAspect)
                    {
                        offset.x = size.x * HudPanelWidth * 0.5f;
                        size.x *= 1f - HudPanelWidth;
                    }
                    float scale = Mathf.Min(1f, Mathf.Min(size.x / MinWidth, size.y / MinHeight));
                    Vector2 virtualSize = size / scale;
                    if (screen.sizeDelta != virtualSize)
                    {
                        screen.sizeDelta = virtualSize;
                    }
                    if (screen.localScale.x != scale)
                    {
                        screen.localScale = new Vector3(scale, scale, 1f);
                    }
                    if (screen.anchoredPosition != offset)
                    {
                        screen.anchoredPosition = offset;
                    }
                    // Both halves are the same size (or one is hidden): the originals lay out on a screen like theirs.
                    if (zone.Holder != null && zone.Holder.sizeDelta != virtualSize)
                    {
                        zone.Holder.sizeDelta = virtualSize;
                    }
                }
            }
        }

        /// <summary>(Re)makes a piece's copies on both halves, without any of its scripts or sounds.</summary>
        private void Build(Piece piece)
        {
            GameObject asleep = new GameObject("Splitscreen mirror (asleep)");
            asleep.SetActive(false);
            for (int slot = 0; slot < 2; slot++)
            {
                if (piece.Copies[slot] != null)
                {
                    Object.Destroy(piece.Copies[slot]);
                }
                piece.Pairs[slot].Clear();
                if (piece.Zone.Screens[slot] == null)
                {
                    continue;
                }
                // Copied under a switched-off parent, so none of its scripts wake up (one is a game singleton).
                GameObject copy = Object.Instantiate(piece.Source.gameObject, asleep.transform, false);
                copy.name = piece.Source.name + " (player " + (slot + 1) + ")";
                Strip(copy);
                copy.transform.SetParent(piece.Zone.Screens[slot], false);
                piece.Copies[slot] = copy;
                Pairs(piece.Source, copy.transform, piece.Pairs[slot]);
            }
            Object.Destroy(asleep);
        }

        /// <summary>Removes everything but what draws: scripts, sounds, animators, layout (the copy takes the original's results).</summary>
        private static void Strip(GameObject copy)
        {
            foreach (TMP_SubMeshUI sub in copy.GetComponentsInChildren<TMP_SubMeshUI>(true))
            {
                Object.DestroyImmediate(sub.gameObject);
            }
            // Scripts first (they may require the other components), then everything else.
            foreach (MonoBehaviour behaviour in copy.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour != null && !Keep(behaviour))
                {
                    Object.DestroyImmediate(behaviour);
                }
            }
            foreach (Component component in copy.GetComponentsInChildren<Component>(true))
            {
                if (component != null && !Keep(component))
                {
                    Object.DestroyImmediate(component);
                }
            }
        }

        private static bool Keep(Component component)
        {
            return component is Transform || component is CanvasRenderer || component is Graphic || component is Mask
                || component is RectMask2D || component is BaseMeshEffect || component is CanvasGroup;
        }

        private static void Pairs(Transform src, Transform dst, List<Pair> into)
        {
            Pair pair = new Pair
            {
                Src = src,
                Dst = dst,
                SrcRect = src as RectTransform,
                DstRect = dst as RectTransform,
                SrcGraphic = src.GetComponent<Graphic>(),
                DstGraphic = dst.GetComponent<Graphic>(),
                SrcImage = src.GetComponent<Image>(),
                DstImage = dst.GetComponent<Image>(),
                SrcRaw = src.GetComponent<RawImage>(),
                DstRaw = dst.GetComponent<RawImage>(),
                SrcText = src.GetComponent<TMP_Text>(),
                DstText = dst.GetComponent<TMP_Text>(),
                SrcGroup = src.GetComponent<CanvasGroup>(),
                DstGroup = dst.GetComponent<CanvasGroup>(),
            };
            into.Add(pair);
            int j = 0;
            for (int i = 0; i < src.childCount; i++)
            {
                Transform child = src.GetChild(i);
                if (IsSubMesh(child))
                {
                    continue;
                }
                while (j < dst.childCount && IsSubMesh(dst.GetChild(j)))
                {
                    j++;
                }
                if (j >= dst.childCount)
                {
                    break;
                }
                Pairs(child, dst.GetChild(j), into);
                j++;
            }
            pair.End = into.Count;
        }

        /// <summary>True when a piece gained or lost parts since its copies were made (a new subtitle line, boss bar).</summary>
        private static bool Changed(Piece piece)
        {
            List<Pair> pairs = piece.Pairs[0].Count > 0 ? piece.Pairs[0] : piece.Pairs[1];
            for (int i = 0; i < pairs.Count;)
            {
                Pair pair = pairs[i];
                if (pair.Src == null || pair.Dst == null)
                {
                    return true;
                }
                // A hidden part is checked when it shows again (the level stats panel shows while the original is off).
                if (!pair.Src.gameObject.activeSelf && !SplitLevelStats.IsPanel(pair.Src))
                {
                    i = pair.End;
                    continue;
                }
                int src = pair.Src.childCount;
                int dst = pair.Dst.childCount;
                if (src != pair.SrcChildren || dst != pair.DstChildren)
                {
                    // Text adds its own extra mesh children on either side; only real parts count.
                    if (Children(pair.Src) != Children(pair.Dst))
                    {
                        return true;
                    }
                    pair.SrcChildren = src;
                    pair.DstChildren = dst;
                }
                i++;
            }
            return false;
        }

        private static int Children(Transform t)
        {
            int count = 0;
            for (int i = 0; i < t.childCount; i++)
            {
                if (!IsSubMesh(t.GetChild(i)))
                {
                    count++;
                }
            }
            return count;
        }

        private static bool IsSubMesh(Transform t)
        {
            return t.GetComponent<TMP_SubMeshUI>() != null;
        }

        /// <summary>Copies one part's state to its copy; false when it's hidden (or gone), so its own parts can be skipped.</summary>
        private static bool Sync(Pair pair, int slot)
        {
            if (pair.Src == null || pair.Dst == null)
            {
                return false;
            }
            // The level stats panel: each half's copy is open while its own player has theirs open.
            bool active = SplitLevelStats.IsPanel(pair.Src) ? SplitLevelStats.Shows(slot) : pair.Src.gameObject.activeSelf;
            if (pair.Dst.gameObject.activeSelf != active)
            {
                pair.Dst.gameObject.SetActive(active);
            }
            if (!active)
            {
                return false;
            }
            RectTransform s = pair.SrcRect;
            RectTransform d = pair.DstRect;
            if (s != null && d != null)
            {
                if (d.anchorMin != s.anchorMin) d.anchorMin = s.anchorMin;
                if (d.anchorMax != s.anchorMax) d.anchorMax = s.anchorMax;
                if (d.pivot != s.pivot) d.pivot = s.pivot;
                if (d.sizeDelta != s.sizeDelta) d.sizeDelta = s.sizeDelta;
                if (d.anchoredPosition != s.anchoredPosition) d.anchoredPosition = s.anchoredPosition;
                if (d.localScale != s.localScale) d.localScale = s.localScale;
                if (d.localRotation != s.localRotation) d.localRotation = s.localRotation;
            }
            if (pair.SrcGraphic != null && pair.DstGraphic != null)
            {
                if (pair.DstGraphic.enabled != pair.SrcGraphic.enabled) pair.DstGraphic.enabled = pair.SrcGraphic.enabled;
                if (pair.DstGraphic.color != pair.SrcGraphic.color) pair.DstGraphic.color = pair.SrcGraphic.color;
            }
            if (pair.SrcImage != null && pair.DstImage != null)
            {
                if (pair.DstImage.sprite != pair.SrcImage.sprite) pair.DstImage.sprite = pair.SrcImage.sprite;
                if (pair.DstImage.fillAmount != pair.SrcImage.fillAmount) pair.DstImage.fillAmount = pair.SrcImage.fillAmount;
            }
            if (pair.SrcRaw != null && pair.DstRaw != null)
            {
                if (pair.DstRaw.texture != pair.SrcRaw.texture) pair.DstRaw.texture = pair.SrcRaw.texture;
                if (pair.DstRaw.uvRect != pair.SrcRaw.uvRect) pair.DstRaw.uvRect = pair.SrcRaw.uvRect;
            }
            if (pair.SrcText != null && pair.DstText != null)
            {
                string text = pair.SrcText.text;
                if (SplitHudText.IsMessageBox(pair.SrcText))
                {
                    // A message naming a control: each half names its own player's (SplitHudText).
                    text = SplitHudText.ForHalf(slot, text);
                }
                if (pair.DstText.text != text) pair.DstText.text = text;
                if (pair.DstText.maxVisibleCharacters != pair.SrcText.maxVisibleCharacters) pair.DstText.maxVisibleCharacters = pair.SrcText.maxVisibleCharacters;
                if (pair.DstText.fontSize != pair.SrcText.fontSize) pair.DstText.fontSize = pair.SrcText.fontSize;
            }
            if (pair.SrcGroup != null && pair.DstGroup != null && pair.DstGroup.alpha != pair.SrcGroup.alpha)
            {
                pair.DstGroup.alpha = pair.SrcGroup.alpha;
            }
            return true;
        }
    }
}
