using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// The terminal's "V1 Color" window (built by <see cref="V1ColorTerminal"/>), working like a weapon's colour
    /// window: PRESET or CUSTOM, five presets, or three colours (paint, metal parts, lights) with red, green, blue
    /// and metal sliders. It shows and changes the colours of the player using the terminal, and its preview is
    /// that player's V1 in their colours, spinning.
    /// </summary>
    internal sealed class V1ColorPage : MonoBehaviour
    {
        private static readonly string[] PartNames = { "Paint", "Metal", "Lights" };
        private static readonly string[] Channels = { "Red", "Green", "Blue", "Metal" };

        /// <summary>Where the weapon model sat in the preview window (the V1 model goes there).</summary>
        public Vector3 ModelPlace;

        private int slot = -1;

        /// <summary>For the test bridge: whose colours the page shows, and its title.</summary>
        public int Slot => this.slot;

        public string Title => this.title != null ? this.title.text : null;
        private bool wired;
        private TMP_Text title;
        private GameObject presets;
        private GameObject custom;
        private Button presetTab;
        private Button customTab;
        private Button[] presetButtons;
        private readonly Slider[,] sliders = new Slider[3, 4];
        private readonly Image[] swatches = new Image[3];
        private readonly Image[] metalSwatches = new Image[3];
        private readonly TMP_Text[] partLabels = new TMP_Text[3];
        private Transform pivot;
        private GameObject model;
        private int modelSlot = -1;
        private float spin;
        private Camera previewCamera;
        private RawImage previewImage;
        private RenderTexture opaque;

        /// <summary>
        /// How far behind its camera the preview V1 stands, in metres. The camera is flat (orthographic), so this doesn't
        /// change its size; right at the camera, V1's shader saw every surface edge-on and drew it as shiny chrome.
        /// </summary>
        private const float PreviewDistance = 10f;

        /// <summary>The preview window's dark grey (measured on screen).</summary>
        private static readonly Color Background = new Color(0.09f, 0.09f, 0.09f, 1f);

        /// <summary>Opened by a player's click: it's theirs (shared code runs as the terminal's user then).</summary>
        private void OnEnable()
        {
            this.Wire();
            this.ShowFor(SplitRunner.IsSplit ? Mathf.Max(0, SplitZones.TerminalUser(out ScreenZone _)) : PlayerContext.P1);
        }

        private void Update()
        {
            int user = SplitRunner.IsSplit ? SplitZones.TerminalUser(out ScreenZone _) : PlayerContext.P1;
            if (user >= 0 && user != this.slot)
            {
                this.ShowFor(user);
            }
            if (this.pivot != null)
            {
                this.spin = (this.spin + Time.unscaledDeltaTime * 40f) % 360f;
                this.pivot.localRotation = Quaternion.AngleAxis(this.spin, Vector3.up);
                if (this.previewCamera != null)
                {
                    // The game's preview script sets the camera's depth range when it opens. Behind the terminal, the
                    // level's baked occlusion would hide V1 (this camera draws no walls).
                    this.previewCamera.farClipPlane = PreviewDistance + 5f;
                    this.previewCamera.useOcclusionCulling = false;
                    this.pivot.position = this.previewCamera.transform.position + this.previewCamera.transform.forward * PreviewDistance;
                }
            }
            this.KeepOpaque();
        }

        /// <summary>
        /// The preview draws into a picture without transparency: the shader's custom colours write their metal amount
        /// as the transparency, so painted parts with no metal came out see-through in the game's own preview picture.
        /// The picture is cleared to the window's colour instead.
        /// </summary>
        private void KeepOpaque()
        {
            RenderTexture current = this.previewCamera != null ? this.previewCamera.targetTexture : null;
            if (current == null || current == this.opaque || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float))
            {
                return;
            }
            if (this.opaque == null || this.opaque.width != current.width || this.opaque.height != current.height)
            {
                this.ReleaseOpaque();
                this.opaque = new RenderTexture(current.width, current.height, 24, RenderTextureFormat.RGB111110Float)
                {
                    name = "Splitscreen V1 preview",
                    filterMode = current.filterMode,
                };
            }
            this.previewCamera.targetTexture = this.opaque;
            this.previewCamera.backgroundColor = Background;
            if (this.previewImage != null)
            {
                this.previewImage.texture = this.opaque;
            }
            // The game's preview script makes a new picture each time the window opens and never uses it again.
            current.Release();
            Destroy(current);
        }

        private void ReleaseOpaque()
        {
            if (this.opaque != null)
            {
                this.opaque.Release();
                Destroy(this.opaque);
                this.opaque = null;
            }
        }

        /// <summary>Finds the copy's parts and hooks up its buttons and sliders, once.</summary>
        private void Wire()
        {
            if (this.wired)
            {
                return;
            }
            this.wired = true;
            this.title = this.transform.Find("Title")?.GetComponent<TMP_Text>();
            Transform window = this.transform.Find("Main Window/Window");
            this.presets = window.Find("Presets").gameObject;
            this.custom = window.Find("Custom").gameObject;
            this.presetTab = window.Find("Type Selection/Preset Button").GetComponent<Button>();
            this.customTab = window.Find("Type Selection/Custom Button").GetComponent<Button>();
            this.presetTab.GetComponent<ShopButton>().PointerClickSuccess += () => this.SetCustom(false);
            this.customTab.GetComponent<ShopButton>().PointerClickSuccess += () => this.SetCustom(true);
            this.presetButtons = new Button[V1Colors.Presets.Length];
            for (int i = 0; i < this.presetButtons.Length; i++)
            {
                Transform template = this.presets.transform.Find("Template " + (i + 1));
                if (template == null)
                {
                    continue;
                }
                int index = i;
                this.presetButtons[i] = template.GetComponent<Button>();
                template.GetComponentInChildren<TMP_Text>(true).text = V1Colors.Presets[i].Name;
                template.GetComponent<ShopButton>().PointerClickSuccess += () => this.SetPreset(index);
            }
            for (int part = 0; part < 3; part++)
            {
                Transform block = this.custom.transform.Find("Colors/Color " + (part + 1));
                if (block == null)
                {
                    continue;
                }
                this.swatches[part] = block.Find("Color Preview Inset/Color Preview")?.GetComponent<Image>();
                this.metalSwatches[part] = block.Find("Color Preview Inset/Color Preview/Metal Preview")?.GetComponent<Image>();
                for (int channel = 0; channel < 4; channel++)
                {
                    Slider slider = block.Find("Sliders/" + Channels[channel] + "/Slider")?.GetComponent<Slider>();
                    this.sliders[part, channel] = slider;
                    if (slider != null)
                    {
                        int number = part + 1;
                        slider.onValueChanged.AddListener(value => this.SliderMoved(number));
                    }
                }
                this.partLabels[part] = AddPartLabel(block, part);
            }
            Transform preview = this.transform.Find("Main Window/Preview Window");
            this.previewCamera = preview.Find("Preview")?.GetComponent<Camera>();
            this.previewImage = preview.Find("Preview")?.GetComponent<RawImage>();
            // V1's material is lit, and the room's lights don't light the preview's layer (the weapons' previews
            // are unlit): a light of its own, from the viewer's side and a little above.
            GameObject lamp = new GameObject("Splitscreen V1 Light");
            lamp.transform.SetParent(preview, false);
            lamp.transform.localRotation = Quaternion.LookRotation(new Vector3(0.3f, -0.5f, 1f), Vector3.up);
            Light light = lamp.AddComponent<Light>();
            light.type = LightType.Directional;
            light.cullingMask = 1 << LayerMask.NameToLayer("Invisible");
            light.intensity = 0.9f;
            light.shadows = LightShadows.None;
            GameObject holder = new GameObject("Splitscreen V1 Model");
            holder.layer = LayerMask.NameToLayer("Invisible");
            this.pivot = holder.transform;
            this.pivot.SetParent(preview, false);
            this.pivot.localPosition = this.ModelPlace;
        }

        /// <summary>A small name on each colour's swatch: which part of V1 it paints.</summary>
        private static TMP_Text AddPartLabel(Transform block, int part)
        {
            Transform inset = block.Find("Color Preview Inset");
            TMP_Text source = block.Find("Sliders/Red/Label")?.GetComponent<TMP_Text>();
            if (inset == null || source == null)
            {
                return null;
            }
            GameObject copy = Instantiate(source.gameObject, inset, false);
            copy.name = "Splitscreen Part Name";
            TMP_Text label = copy.GetComponent<TMP_Text>();
            label.text = PartNames[part];
            label.color = Color.white;
            label.fontSize = source.fontSize * 0.6f;
            label.enableAutoSizing = false;
            label.alignment = TextAlignmentOptions.Bottom;
            label.raycastTarget = false;
            RectTransform rect = (RectTransform)copy.transform;
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.offsetMin = new Vector2(-4f, -2f);
            rect.offsetMax = new Vector2(4f, 0f);
            rect.SetAsLastSibling();
            return label;
        }

        /// <summary>Shows a player's colours and V1.</summary>
        private void ShowFor(int player)
        {
            this.slot = player;
            if (this.title != null)
            {
                this.title.text = SplitRunner.IsSplit ? $"V1 Color: Player {player + 1}" : "V1 Color";
            }
            this.Refresh();
            this.ShowModel();
        }

        private void SetCustom(bool on)
        {
            V1Colors.SetCustom(this.slot, on);
            this.Refresh();
        }

        private void SetPreset(int index)
        {
            V1Colors.SetPreset(this.slot, index);
            this.Refresh();
        }

        private void SliderMoved(int number)
        {
            int part = number - 1;
            Color color = new Color(this.Value(part, 0), this.Value(part, 1), this.Value(part, 2), this.Value(part, 3));
            V1Colors.SetCustomColor(this.slot, number, color);
            this.ShowSwatch(part, color);
        }

        private float Value(int part, int channel)
        {
            Slider slider = this.sliders[part, channel];
            return slider != null ? slider.value : 0f;
        }

        /// <summary>Puts the page's buttons and sliders in step with the player's colours, as the weapon page does.</summary>
        private void Refresh()
        {
            bool isCustom = V1Colors.IsCustom(this.slot);
            this.presets.SetActive(!isCustom);
            this.custom.SetActive(isCustom);
            SetTab(this.presetTab, isCustom);
            SetTab(this.customTab, !isCustom);
            int preset = V1Colors.Preset(this.slot);
            for (int i = 0; i < this.presetButtons.Length; i++)
            {
                if (this.presetButtons[i] != null)
                {
                    SetTab(this.presetButtons[i], i != preset);
                }
            }
            for (int part = 0; part < 3; part++)
            {
                Color color = V1Colors.Custom(this.slot, part + 1);
                float[] values = { color.r, color.g, color.b, color.a };
                for (int channel = 0; channel < 4; channel++)
                {
                    this.sliders[part, channel]?.SetValueWithoutNotify(values[channel]);
                }
                this.ShowSwatch(part, color);
            }
        }

        /// <summary>A button that can be pressed, or the chosen one (greyed and inert), like the weapon page's.</summary>
        private static void SetTab(Button button, bool pressable)
        {
            button.interactable = pressable;
            if (button.GetComponent<ShopButton>() is ShopButton shopButton)
            {
                shopButton.deactivated = !pressable;
            }
        }

        private void ShowSwatch(int part, Color color)
        {
            if (this.swatches[part] != null)
            {
                this.swatches[part].color = new Color(color.r, color.g, color.b);
            }
            if (this.partLabels[part] != null)
            {
                // Dark text on light colours, light on dark.
                this.partLabels[part].color = color.r * 0.3f + color.g * 0.59f + color.b * 0.11f > 0.5f ? Color.black : Color.white;
            }
            if (this.metalSwatches[part] != null)
            {
                // As the weapon page shows metal: a grey sheen, lighter on dark colours.
                float grey = (color.r + color.g + color.b) / 3f < 0.9f ? 1f : 0.7f;
                this.metalSwatches[part].color = new Color(grey, grey, grey, color.a);
            }
        }

        /// <summary>The preview: a copy of the player's own V1 body (no scripts, weapons or physics), in their colours.</summary>
        private void ShowModel()
        {
            SplitSession session = SplitSession.Current;
            if (this.pivot == null || (this.model != null && this.modelSlot == this.slot))
            {
                return;
            }
            if (this.model != null)
            {
                V1Colors.Untrack(this.model);
                Destroy(this.model);
                this.model = null;
            }
            GameObject owner = session != null ? session.Rigs[this.slot].Root : MonoSingleton<NewMovement>.Instance?.gameObject;
            PlayerAnimations body = owner != null ? owner.GetComponentInChildren<PlayerAnimations>(true) : null;
            if (body == null)
            {
                return;
            }
            this.model = V1Model.Copy(body.gameObject, this.pivot, ((RectTransform)this.transform.Find("Main Window/Preview Window/Preview")).rect.height);
            this.modelSlot = this.slot;
            V1Colors.TrackCopy(this.model, body.gameObject, this.slot);
        }

        private void OnDestroy()
        {
            this.ReleaseOpaque();
            V1Colors.Untrack(this.model);
        }
    }
}
