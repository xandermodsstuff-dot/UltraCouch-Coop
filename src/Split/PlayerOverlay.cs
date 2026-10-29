using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The game's flat HUD (crosshair, hurt flash, parry flash, underwater tint, power-up vignette) lives on one
    /// full-screen overlay canvas shared with the menus. In split-screen each player gets their own overlay canvas
    /// whose content is confined to their half: player 1's pieces move onto player 1's, and player 2 gets copies
    /// on theirs. Menus, subtitles, boss bars and messages stay on the shared overlay.
    /// </summary>
    internal sealed class PlayerOverlay
    {
        /// <summary>Direct children of the game's overlay that belong to one player.</summary>
        private static readonly string[] PerPlayerPieces = { "UnderwaterOverlay", "PowerUpVignette", "HurtScreen", "Crosshair Filler", "ParryFlash" };

        public Canvas Shared { get; private set; }
        public readonly GameObject[] Roots = new GameObject[2];

        /// <summary>The container on each player's overlay that covers exactly their part of the screen.</summary>
        public RectTransform Half(int slot)
        {
            return this.halves[slot];
        }
        /// <summary>One of a player's own overlay pieces (e.g. "ParryFlash"), or null.</summary>
        public GameObject Piece(int slot, string name)
        {
            Transform half = slot >= 0 && slot < 2 ? this.halves[slot] : null;
            return half != null ? half.Find(name)?.gameObject : null;
        }

        private readonly RectTransform[] halves = new RectTransform[2];
        private readonly List<Transform> movedPieces = new List<Transform>();
        private readonly List<int> movedSiblingIndexes = new List<int>();
        private CanvasGroup sharedGroup;
        private CanvasGroup[] groups = new CanvasGroup[2];
        private readonly Canvas[] canvases = new Canvas[2];

        /// <summary>
        /// Builds both players' overlays. Player 2's is left under <paramref name="holder"/> (asleep) for the session
        /// to wake with player 2; <paramref name="remap"/> learns player 1's piece → player 2's copy.
        /// </summary>
        public static PlayerOverlay Create(Canvas shared, GameObject holder, ReferenceRemap remap)
        {
            PlayerOverlay overlay = new PlayerOverlay { Shared = shared, sharedGroup = shared.GetComponent<CanvasGroup>() };
            overlay.Roots[0] = overlay.MakeCanvas("Player 1 Overlay", 0, shared);
            SceneManager.MoveGameObjectToScene(overlay.Roots[0], shared.gameObject.scene);
            overlay.Roots[1] = overlay.MakeCanvas("Player 2 Overlay", 1, shared);
            overlay.Roots[1].transform.SetParent(holder.transform, false);

            foreach (string name in PerPlayerPieces)
            {
                Transform piece = shared.transform.Find(name);
                if (piece == null)
                {
                    Plugin.Log.LogWarning($"Overlay piece '{name}' not found; it stays shared");
                    continue;
                }
                overlay.movedPieces.Add(piece);
                overlay.movedSiblingIndexes.Add(piece.GetSiblingIndex());
            }
            foreach (Transform piece in overlay.movedPieces)
            {
                piece.SetParent(overlay.halves[0], false);
                GameObject copy = Object.Instantiate(piece.gameObject, overlay.halves[1], false);
                copy.name = piece.name;
                remap.AddTree(piece, copy.transform);
            }
            return overlay;
        }

        private GameObject MakeCanvas(string name, int slot, Canvas shared)
        {
            GameObject root = new GameObject(name, typeof(RectTransform));
            root.layer = shared.gameObject.layer;
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Just under the shared overlay, so the pause menu and messages stay on top.
            canvas.sortingOrder = shared.sortingOrder - 1;
            canvas.pixelPerfect = shared.pixelPerfect;
            canvas.additionalShaderChannels = shared.additionalShaderChannels;
            CanvasScaler original = shared.GetComponent<CanvasScaler>();
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            if (original != null)
            {
                scaler.uiScaleMode = original.uiScaleMode;
                scaler.referenceResolution = original.referenceResolution;
                scaler.screenMatchMode = original.screenMatchMode;
                scaler.matchWidthOrHeight = original.matchWidthOrHeight;
                scaler.referencePixelsPerUnit = original.referencePixelsPerUnit;
                scaler.scaleFactor = original.scaleFactor;
                scaler.physicalUnit = original.physicalUnit;
                scaler.fallbackScreenDPI = original.fallbackScreenDPI;
                scaler.defaultSpriteDPI = original.defaultSpriteDPI;
                scaler.dynamicPixelsPerUnit = original.dynamicPixelsPerUnit;
            }
            CanvasGroup group = root.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            this.groups[slot] = group;

            GameObject half = new GameObject("Half", typeof(RectTransform));
            half.layer = root.layer;
            half.transform.SetParent(root.transform, false);
            RectTransform rt = (RectTransform)half.transform;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            this.halves[slot] = rt;
            return root;
        }

        /// <summary>Every frame: each overlay covers its player's half, and hides when the game hides its own.</summary>
        public void Update()
        {
            bool visible = this.Shared != null && this.Shared.isActiveAndEnabled;
            float alpha = this.sharedGroup != null ? this.sharedGroup.alpha : 1f;
            for (int slot = 0; slot < 2; slot++)
            {
                if (this.halves[slot] == null)
                {
                    continue;
                }
                // Only real changes are written: each write makes the canvas lay itself out and rebuild again.
                Rect rect = SplitView.RectFor(slot);
                if (this.halves[slot].anchorMin != rect.min || this.halves[slot].anchorMax != rect.max)
                {
                    this.halves[slot].anchorMin = rect.min;
                    this.halves[slot].anchorMax = rect.max;
                }
                if (this.groups[slot].alpha != alpha)
                {
                    this.groups[slot].alpha = alpha;
                }
                Canvas canvas = this.canvases[slot] != null ? this.canvases[slot] : (this.canvases[slot] = this.Roots[slot].GetComponent<Canvas>());
                // A player whose view is hidden behind the other's full-screen view shows none of their overlay.
                bool show = visible && rect.width > 0f;
                if (canvas.enabled != show)
                {
                    canvas.enabled = show;
                }
            }
        }

        /// <summary>Split-screen ending mid-level: player 1's pieces go back to the shared overlay.</summary>
        public void End()
        {
            if (this.Shared != null)
            {
                for (int i = 0; i < this.movedPieces.Count; i++)
                {
                    if (this.movedPieces[i] != null)
                    {
                        this.movedPieces[i].SetParent(this.Shared.transform, false);
                        this.movedPieces[i].SetSiblingIndex(this.movedSiblingIndexes[i]);
                    }
                }
            }
            foreach (GameObject root in this.Roots)
            {
                if (root != null)
                {
                    Object.Destroy(root);
                }
            }
        }
    }
}
