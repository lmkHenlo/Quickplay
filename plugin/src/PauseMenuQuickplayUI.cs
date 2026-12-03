using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Mirror;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;

namespace Quickplay
{
    internal static class PauseMenuQuickplayUI
    {
        private const string ButtonObjectName = "Quickplay Find New Match Button";
        private const int VanillaMaxButtonCount = 6;
        private const float MinLeftScreenPadding = 20f;

        private static readonly MethodInfo UpdateButtonOffsetsMethod =
            AccessTools.Method(typeof(PauseMenu), "UpdateButtonOffsets");

        private static readonly FieldInfo MainMenuButtonLocAdjustmentsField =
            AccessTools.Field(typeof(MainMenuButton), "locAdjustments");

        private static readonly FieldInfo MainMenuButtonDefaultWidthField =
            AccessTools.Field(typeof(MainMenuButton), "defaultWidth");

        private static readonly FieldInfo MainMenuButtonDefaultFontSizeField =
            AccessTools.Field(typeof(MainMenuButton), "defaultFontSize");

        private static readonly FieldInfo MainMenuButtonLabelField =
            AccessTools.Field(typeof(MainMenuButton), "label");

        private static readonly FieldInfo MainMenuButtonRectTransformField =
            AccessTools.Field(typeof(MainMenuButton), "rectTransform");

        private static readonly MethodInfo MainMenuButtonOnLocaleChangedMethod =
            AccessTools.Method(typeof(MainMenuButton), "OnLocaleChanged");

        private static readonly FieldInfo LocAdjustmentFontSizeField =
            MainMenuButtonLocAdjustmentsField?.FieldType.GetElementType() != null
                ? AccessTools.Field(MainMenuButtonLocAdjustmentsField.FieldType.GetElementType(), "fontSize")
                : null;

        private static readonly Vector3[] WorldCornersBuffer = new Vector3[4];

        private sealed class ButtonOriginalMetrics
        {
            internal Button Button;
            internal RectTransform Rect;
            internal LayoutElement LayoutElement;
            internal MainMenuButton MmButton;
            internal TMP_Text Label;
            internal float OriginalHeight;
            internal float OriginalPreferredHeight;
            internal float OriginalMinHeight;
            internal float OriginalFontSize;
            internal float[] OriginalLocFontSizes;
        }

        private sealed class LayoutSnapshot
        {
            internal PauseMenu Menu;
            internal RectTransform ContainerRect;
            internal VerticalLayoutGroup LayoutGroup;
            internal float OriginalSpacing;
            internal int OriginalPaddingLeft;
            internal int OriginalPaddingRight;
            internal int OriginalPaddingTop;
            internal int OriginalPaddingBottom;
            internal float OriginalHorizontalOffset;
            internal float ReferenceButtonHeight;
            internal readonly List<ButtonOriginalMetrics> Buttons = new List<ButtonOriginalMetrics>();
            internal int LastAppliedActiveCount = -1;
            internal int LastContainerChildCount = -1;
        }

        private static GameObject _buttonObject;
        private static TMP_Text _buttonLabel;
        private static Vector4 _origLabelMargin;
        private static bool _hasOrigLabelMargin;
        private static LayoutSnapshot _snapshot;

        internal static void Cleanup()
        {
            if (_buttonObject != null)
            {
                UnityEngine.Object.Destroy(_buttonObject);
                _buttonObject = null;
            }

            _buttonLabel = null;
            _hasOrigLabelMargin = false;
            _snapshot = null;
        }

        internal static void RefreshVisibilityIfActive()
        {
            if (_snapshot != null && _snapshot.Menu != null)
            {
                UpdateVisibility(_snapshot.Menu);
            }
        }

        internal static void OnDimensionsChanged()
        {
            if (_buttonObject != null && _buttonObject.activeInHierarchy)
            {
                UpdateLabelSafeLeftMargin();
            }
        }

        internal static void InjectBeforeAwake(PauseMenu pauseMenu)
        {
            if (pauseMenu == null || !Plugin.Enabled.Value)
            {
                return;
            }

            if (pauseMenu.menuButtonContainer == null || pauseMenu.exitGameButton == null)
            {
                Plugin.Log.LogWarning("PauseMenu button container or exitGameButton is null; skipping Pause Menu Quickplay injection.");
                return;
            }

            Transform container = pauseMenu.menuButtonContainer.transform;
            Transform existing = container.Find(ButtonObjectName);
            if (existing != null)
            {
                _buttonObject = existing.gameObject;
                TMP_Text existingLabel = existing.GetComponentInChildren<TMP_Text>(true);
                if (!ReferenceEquals(existingLabel, _buttonLabel))
                {
                    _buttonLabel = existingLabel;
                    _hasOrigLabelMargin = false;
                    CaptureOriginalLabelMargin();
                }

                RefreshLabel();
                if (_snapshot == null || _snapshot.Menu != pauseMenu)
                {
                    _snapshot = CaptureLayoutSnapshot(pauseMenu, container);
                }

                return;
            }

            int exitIndex = pauseMenu.exitGameButton.transform.GetSiblingIndex();
            GameObject clone = CreateClonedButton(pauseMenu.exitGameButton.gameObject, container, exitIndex);
            if (clone == null)
            {
                return;
            }

            _buttonObject = clone;
            _buttonLabel = clone.GetComponentInChildren<TMP_Text>(true);
            _hasOrigLabelMargin = false;
            CaptureOriginalLabelMargin();
            RefreshLabel();

            // Start hidden until UpdateVisibility runs in UpdateInviteButtonEnabled / PauseInternal.
            clone.SetActive(false);

            _snapshot = CaptureLayoutSnapshot(pauseMenu, container);

            Plugin.LogDebug($"Injected Pause Menu 'Find new match' button at sibling index {exitIndex} (refHeight={_snapshot.ReferenceButtonHeight:F1}, origSpacing={_snapshot.OriginalSpacing:F1}, origHorizOffset={_snapshot.OriginalHorizontalOffset:F1}).");
        }

        internal static void UpdateVisibility(PauseMenu pauseMenu)
        {
            try
            {
                if (pauseMenu == null || _buttonObject == null)
                {
                    return;
                }

                bool shouldShow = Plugin.Enabled != null
                    && Plugin.Enabled.Value
                    && NetworkClient.active
                    && !NetworkServer.active
                    && !BNetworkManager.CurrentlyPlayingOffline
                    && !BNetworkManager.IsOfflineOrLoggedOut;

                bool visibilityChanged = _buttonObject.activeSelf != shouldShow;
                if (visibilityChanged)
                {
                    _buttonObject.SetActive(shouldShow);
                }

                if (pauseMenu.menuButtonContainer != null)
                {
                    Transform container = pauseMenu.menuButtonContainer.transform;
                    if (_snapshot == null || _snapshot.Menu != pauseMenu)
                    {
                        _snapshot = CaptureLayoutSnapshot(pauseMenu, container);
                    }
                    else if (container.childCount != _snapshot.LastContainerChildCount)
                    {
                        // Account for buttons injected by other mods after PauseMenu.Awake Prefix without losing
                        // original baseline metrics for buttons already captured.
                        SyncNewContainerButtons(_snapshot, container);
                    }
                }

                bool layoutChanged = ApplyResponsiveLayout(pauseMenu);

                if (visibilityChanged || layoutChanged)
                {
                    if (UpdateButtonOffsetsMethod != null)
                    {
                        UpdateButtonOffsetsMethod.Invoke(pauseMenu, null);
                    }

                    SyncMainMenuButtonDefaultWidths(_snapshot);

                    if (_snapshot != null && _snapshot.ContainerRect != null)
                    {
                        LayoutRebuilder.ForceRebuildLayoutImmediate(_snapshot.ContainerRect);
                    }
                }

                if (shouldShow)
                {
                    UpdateLabelSafeLeftMargin();
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Error in PauseMenuQuickplayUI.UpdateVisibility: " + ex);
            }
        }

        internal static void RefreshLabel()
        {
            if (_buttonLabel != null)
            {
                _buttonLabel.text = QuickplayLocalization.Get(QuickplayTextKey.FindNewMatch);
                float maxFont = _buttonLabel.fontSizeMax > 0f ? _buttonLabel.fontSizeMax : _buttonLabel.fontSize;
                ConfigureSingleLineAutoSize(_buttonLabel, maxFont);
            }

            if (_snapshot != null && _snapshot.Menu != null && _buttonObject != null && _buttonObject.activeInHierarchy)
            {
                if (UpdateButtonOffsetsMethod != null)
                {
                    UpdateButtonOffsetsMethod.Invoke(_snapshot.Menu, null);
                }

                SyncMainMenuButtonDefaultWidths(_snapshot);
                UpdateLabelSafeLeftMargin();
            }
            else if (_buttonLabel != null)
            {
                UpdateLabelSafeLeftMargin();
            }
        }

        private static GameObject CreateClonedButton(GameObject template, Transform container, int insertIndex)
        {
            // Clone under an inactive staging parent so LocalizeStringEvent and MainMenuButton.Awake do not run
            // before we strip vanilla localization and Exit-to-Main-Menu locAdjustments.
            GameObject stagingParent = new GameObject("__QuickplayPauseCloneStage");
            stagingParent.SetActive(false);

            try
            {
                GameObject clone = UnityEngine.Object.Instantiate(template, stagingParent.transform, false);
                clone.name = ButtonObjectName;

                LocalizeStringEvent[] locEvents = clone.GetComponentsInChildren<LocalizeStringEvent>(true);
                for (int i = 0; i < locEvents.Length; i++)
                {
                    UnityEngine.Object.DestroyImmediate(locEvents[i]);
                }

                MainMenuButton mmButton = clone.GetComponent<MainMenuButton>();
                if (mmButton != null && MainMenuButtonLocAdjustmentsField != null)
                {
                    Type elemType = MainMenuButtonLocAdjustmentsField.FieldType.GetElementType();
                    if (elemType != null)
                    {
                        MainMenuButtonLocAdjustmentsField.SetValue(mmButton, Array.CreateInstance(elemType, 0));
                    }
                }

                Button button = clone.GetComponent<Button>();
                if (button != null)
                {
                    button.onClick = new Button.ButtonClickedEvent();
                    button.onClick.AddListener(QuickplayAutoRequeue.TriggerImmediateRequeueFromPauseMenu);
                }

                clone.SetActive(false);
                clone.transform.SetParent(container, false);
                clone.transform.SetSiblingIndex(insertIndex);
                return clone;
            }
            finally
            {
                UnityEngine.Object.Destroy(stagingParent);
            }
        }

        private static LayoutSnapshot CaptureLayoutSnapshot(PauseMenu pauseMenu, Transform container)
        {
            VerticalLayoutGroup vlg = container.GetComponent<VerticalLayoutGroup>();
            LayoutSnapshot snapshot = new LayoutSnapshot
            {
                Menu = pauseMenu,
                ContainerRect = container as RectTransform,
                LayoutGroup = vlg,
                OriginalSpacing = vlg != null ? vlg.spacing : 0f,
                OriginalPaddingLeft = vlg != null ? vlg.padding.left : 0,
                OriginalPaddingRight = vlg != null ? vlg.padding.right : 0,
                OriginalPaddingTop = vlg != null ? vlg.padding.top : 0,
                OriginalPaddingBottom = vlg != null ? vlg.padding.bottom : 0,
                OriginalHorizontalOffset = pauseMenu.buttonHorizontalOffset,
                ReferenceButtonHeight = 0f,
                LastContainerChildCount = container.childCount
            };

            SyncNewContainerButtons(snapshot, container);
            return snapshot;
        }

        private static void SyncNewContainerButtons(LayoutSnapshot snapshot, Transform container)
        {
            snapshot.LastContainerChildCount = container.childCount;
            Button[] buttons = container.GetComponentsInChildren<Button>(true);
            bool addedAny = false;

            for (int i = 0; i < buttons.Length; i++)
            {
                Button btn = buttons[i];
                if (btn == null)
                {
                    continue;
                }

                bool alreadyTracked = false;
                for (int j = 0; j < snapshot.Buttons.Count; j++)
                {
                    if (snapshot.Buttons[j].Button == btn)
                    {
                        alreadyTracked = true;
                        break;
                    }
                }

                if (alreadyTracked)
                {
                    continue;
                }

                RectTransform rect = btn.GetComponent<RectTransform>();
                LayoutElement le = btn.GetComponent<LayoutElement>();
                MainMenuButton mmBtn = btn.GetComponent<MainMenuButton>();
                TMP_Text label = GetButtonLabel(btn, mmBtn);

                float origHeight = rect != null ? rect.sizeDelta.y : 0f;
                if (origHeight <= 0f && rect != null)
                {
                    origHeight = rect.rect.height;
                }

                float origPrefHeight = le != null ? le.preferredHeight : -1f;
                float origMinHeight = le != null ? le.minHeight : -1f;
                float origFontSize = GetOriginalFontSize(mmBtn, label);
                float[] origLocFontSizes = CaptureLocAdjustmentFontSizes(mmBtn);

                if (snapshot.ReferenceButtonHeight <= 0f)
                {
                    snapshot.ReferenceButtonHeight = origPrefHeight > 0f ? origPrefHeight : origHeight;
                }

                snapshot.Buttons.Add(new ButtonOriginalMetrics
                {
                    Button = btn,
                    Rect = rect,
                    LayoutElement = le,
                    MmButton = mmBtn,
                    Label = label,
                    OriginalHeight = origHeight,
                    OriginalPreferredHeight = origPrefHeight,
                    OriginalMinHeight = origMinHeight,
                    OriginalFontSize = origFontSize,
                    OriginalLocFontSizes = origLocFontSizes
                });
                addedAny = true;
            }

            if (addedAny)
            {
                snapshot.LastAppliedActiveCount = -1;
            }
        }

        private static void SyncMainMenuButtonDefaultWidths(LayoutSnapshot snapshot)
        {
            if (snapshot == null || MainMenuButtonDefaultWidthField == null)
            {
                return;
            }

            for (int i = 0; i < snapshot.Buttons.Count; i++)
            {
                ButtonOriginalMetrics m = snapshot.Buttons[i];
                if (m.MmButton != null && m.Rect != null)
                {
                    float width = m.Rect.sizeDelta.x;
                    if (width > 0f)
                    {
                        MainMenuButtonDefaultWidthField.SetValue(m.MmButton, width);
                    }
                }
            }
        }

        private static bool ApplyResponsiveLayout(PauseMenu pauseMenu)
        {
            if (_snapshot == null || _snapshot.Menu != pauseMenu)
            {
                return false;
            }

            int activeCount = 0;
            for (int i = 0; i < _snapshot.Buttons.Count; i++)
            {
                Button btn = _snapshot.Buttons[i].Button;
                if (btn != null && btn.gameObject.activeSelf)
                {
                    activeCount++;
                }
            }

            if (activeCount == _snapshot.LastAppliedActiveCount)
            {
                return false;
            }

            _snapshot.LastAppliedActiveCount = activeCount;

            bool shouldCompact = activeCount > VanillaMaxButtonCount && _snapshot.ReferenceButtonHeight > 0f;
            if (!shouldCompact)
            {
                RestoreOriginalLayout(pauseMenu);
                return true;
            }

            float origHeight = _snapshot.ReferenceButtonHeight;
            float origSpacing = _snapshot.OriginalSpacing;
            float vanillaStackHeight = VanillaMaxButtonCount * origHeight + (VanillaMaxButtonCount - 1) * origSpacing;

            float compactSpacing = Mathf.Max(2f, Mathf.Round(origSpacing * 0.65f));
            float compactHeight = Mathf.Floor((vanillaStackHeight - (activeCount - 1) * compactSpacing) / activeCount);
            compactHeight = Mathf.Clamp(compactHeight, origHeight * 0.72f, origHeight);

            float heightRatio = compactHeight / origHeight;
            float fontRatio = Mathf.Clamp(heightRatio, 0.84f, 0.94f);

            if (_snapshot.LayoutGroup != null)
            {
                _snapshot.LayoutGroup.spacing = compactSpacing;
                _snapshot.LayoutGroup.padding.bottom = Mathf.RoundToInt(_snapshot.OriginalPaddingBottom * 0.75f);
            }

            // Keep the bottom button's horizontal width aligned with vanilla's 6-button arc.
            pauseMenu.buttonHorizontalOffset = _snapshot.OriginalHorizontalOffset * (float)(VanillaMaxButtonCount - 1) / (activeCount - 1);

            for (int i = 0; i < _snapshot.Buttons.Count; i++)
            {
                ButtonOriginalMetrics m = _snapshot.Buttons[i];
                if (m.Button == null)
                {
                    continue;
                }

                if (m.Rect != null)
                {
                    m.Rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, compactHeight);
                }

                if (m.LayoutElement != null)
                {
                    if (m.OriginalPreferredHeight > 0f)
                    {
                        m.LayoutElement.preferredHeight = compactHeight;
                    }

                    if (m.OriginalMinHeight > 0f)
                    {
                        m.LayoutElement.minHeight = Mathf.Min(m.OriginalMinHeight, compactHeight);
                    }
                }

                if (m.OriginalFontSize > 0f)
                {
                    ApplyFontSize(m, m.OriginalFontSize * fontRatio, fontRatio);
                }
            }

            Plugin.LogDebug($"Compacted Pause Menu for {activeCount} active buttons: height {origHeight:F1}->{compactHeight:F1}, spacing {origSpacing:F1}->{compactSpacing:F1}, horizOffset {_snapshot.OriginalHorizontalOffset:F1}->{pauseMenu.buttonHorizontalOffset:F1}, fontRatio={fontRatio:F2}.");
            return true;
        }

        private static void RestoreOriginalLayout(PauseMenu pauseMenu)
        {
            if (_snapshot.LayoutGroup != null)
            {
                _snapshot.LayoutGroup.spacing = _snapshot.OriginalSpacing;
                _snapshot.LayoutGroup.padding.bottom = _snapshot.OriginalPaddingBottom;
            }

            pauseMenu.buttonHorizontalOffset = _snapshot.OriginalHorizontalOffset;

            for (int i = 0; i < _snapshot.Buttons.Count; i++)
            {
                ButtonOriginalMetrics m = _snapshot.Buttons[i];
                if (m.Button == null)
                {
                    continue;
                }

                if (m.Rect != null && m.OriginalHeight > 0f)
                {
                    m.Rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, m.OriginalHeight);
                }

                if (m.LayoutElement != null)
                {
                    if (m.OriginalPreferredHeight > 0f)
                    {
                        m.LayoutElement.preferredHeight = m.OriginalPreferredHeight;
                    }

                    if (m.OriginalMinHeight > 0f)
                    {
                        m.LayoutElement.minHeight = m.OriginalMinHeight;
                    }
                }

                if (m.OriginalFontSize > 0f)
                {
                    ApplyFontSize(m, m.OriginalFontSize, 1f);
                }
            }
        }

        private static TMP_Text GetButtonLabel(Button button, MainMenuButton mmButton)
        {
            if (mmButton != null && MainMenuButtonLabelField != null)
            {
                TMP_Text label = MainMenuButtonLabelField.GetValue(mmButton) as TMP_Text;
                if (label != null)
                {
                    return label;
                }
            }

            return button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
        }

        private static float GetOriginalFontSize(MainMenuButton mmButton, TMP_Text label)
        {
            if (mmButton != null && MainMenuButtonRectTransformField != null && MainMenuButtonDefaultFontSizeField != null)
            {
                bool hasAwakened = MainMenuButtonRectTransformField.GetValue(mmButton) != null;
                if (hasAwakened
                    && MainMenuButtonDefaultFontSizeField.GetValue(mmButton) is float cached
                    && cached > 0f)
                {
                    return cached;
                }
            }

            return label != null ? label.fontSize : 0f;
        }

        private static float[] CaptureLocAdjustmentFontSizes(MainMenuButton mmButton)
        {
            if (mmButton == null || MainMenuButtonLocAdjustmentsField == null || LocAdjustmentFontSizeField == null)
            {
                return null;
            }

            Array adjustments = MainMenuButtonLocAdjustmentsField.GetValue(mmButton) as Array;
            if (adjustments == null || adjustments.Length == 0)
            {
                return null;
            }

            float[] sizes = new float[adjustments.Length];
            for (int i = 0; i < adjustments.Length; i++)
            {
                object item = adjustments.GetValue(i);
                if (item != null && LocAdjustmentFontSizeField.GetValue(item) is float sz)
                {
                    sizes[i] = sz;
                }
            }

            return sizes;
        }

        private static void ApplyFontSize(ButtonOriginalMetrics m, float fontSize, float locRatio)
        {
            if (m.MmButton != null && m.OriginalLocFontSizes != null
                && MainMenuButtonLocAdjustmentsField != null && LocAdjustmentFontSizeField != null)
            {
                Array adjustments = MainMenuButtonLocAdjustmentsField.GetValue(m.MmButton) as Array;
                if (adjustments != null)
                {
                    int len = Math.Min(adjustments.Length, m.OriginalLocFontSizes.Length);
                    for (int i = 0; i < len; i++)
                    {
                        float origLocSize = m.OriginalLocFontSizes[i];
                        if (origLocSize > 0f)
                        {
                            object item = adjustments.GetValue(i);
                            if (item != null)
                            {
                                LocAdjustmentFontSizeField.SetValue(item, origLocSize * locRatio);
                                adjustments.SetValue(item, i);
                            }
                        }
                    }
                }
            }

            if (m.MmButton != null && MainMenuButtonDefaultFontSizeField != null)
            {
                MainMenuButtonDefaultFontSizeField.SetValue(m.MmButton, fontSize);
            }

            if (m.Label != null)
            {
                if (ReferenceEquals(m.Label, _buttonLabel))
                {
                    ConfigureSingleLineAutoSize(m.Label, fontSize);
                }
                else
                {
                    bool hasAwakened = m.MmButton != null
                        && MainMenuButtonRectTransformField != null
                        && MainMenuButtonRectTransformField.GetValue(m.MmButton) != null;

                    if (hasAwakened && MainMenuButtonOnLocaleChangedMethod != null)
                    {
                        MainMenuButtonOnLocaleChangedMethod.Invoke(m.MmButton, null);
                    }
                    else
                    {
                        m.Label.fontSize = fontSize;
                    }
                }
            }
        }

        private static void ConfigureSingleLineAutoSize(TMP_Text label, float maxFontSize)
        {
            if (label == null)
            {
                return;
            }

            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.enableAutoSizing = true;

            if (maxFontSize > 0f)
            {
                label.fontSizeMax = maxFontSize;
                label.fontSizeMin = Mathf.Max(12f, maxFontSize * 0.55f);
                label.fontSize = maxFontSize;
            }
        }

        private static void CaptureOriginalLabelMargin()
        {
            if (_buttonLabel != null)
            {
                _origLabelMargin = _buttonLabel.margin;
                _hasOrigLabelMargin = true;
            }
        }

        private static void UpdateLabelSafeLeftMargin()
        {
            if (_buttonLabel == null)
            {
                return;
            }

            if (!_hasOrigLabelMargin)
            {
                CaptureOriginalLabelMargin();
            }

            RectTransform labelRect = _buttonLabel.rectTransform;
            Canvas canvas = _buttonLabel.canvas != null
                ? _buttonLabel.canvas
                : _buttonLabel.GetComponentInParent<Canvas>(true);
            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
            if (labelRect == null || rootCanvas == null)
            {
                return;
            }

            // World-space canvases (e.g. VR HUD rigs) are not clipped by a 2D viewport left edge.
            if (rootCanvas.renderMode == RenderMode.WorldSpace)
            {
                return;
            }

            RectTransform canvasRect = rootCanvas.transform as RectTransform;
            if (canvasRect == null)
            {
                return;
            }

            labelRect.GetWorldCorners(WorldCornersBuffer);

            float leftLocalInCanvas = canvasRect.InverseTransformPoint(WorldCornersBuffer[0]).x;
            float rightLocalInCanvas = canvasRect.InverseTransformPoint(WorldCornersBuffer[3]).x;
            float labelLeftInCanvas = leftLocalInCanvas - canvasRect.rect.xMin;
            float labelWidthInCanvas = Mathf.Abs(rightLocalInCanvas - leftLocalInCanvas);
            float scaleToLocal = (labelWidthInCanvas > 0.01f && labelRect.rect.width > 0.01f)
                ? (labelRect.rect.width / labelWidthInCanvas)
                : 1f;

            float neededLeftMargin = Mathf.Max(
                _origLabelMargin.x,
                (MinLeftScreenPadding - labelLeftInCanvas) * scaleToLocal
            );

            Vector4 margin = _origLabelMargin;
            margin.x = neededLeftMargin;

            // Avoid dirtying TMP auto-size layout & mesh generation when the computed margin has not changed.
            if ((_buttonLabel.margin - margin).sqrMagnitude > 0.001f)
            {
                _buttonLabel.margin = margin;
                Plugin.LogDebug($"Pause Menu label safe margin updated: labelLeftInCanvas={labelLeftInCanvas:F1}, leftMargin={neededLeftMargin:F1}.");
            }
        }
    }
}
