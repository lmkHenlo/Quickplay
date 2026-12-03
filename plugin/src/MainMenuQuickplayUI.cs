using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;

namespace Quickplay
{
    internal static class MainMenuQuickplayUI
    {
        private const string QuickplayObjectName = "Quickplay";

        // Verified against Super Battle Golf 1.4.1-823 level0:
        // Vanilla stack: Logo (380.2) + Spacing (15) + 6 * 92 + 7 * 6 + padBottom (75) = 1064.2 / 1080 px.
        // Compacted 7-button stack: Logo (340) + Spacing (4) + 7 * 84 + 8 * 5 + padBottom (68) = 1040.0 / 1080 px.
        private const float VanillaLogoHeight = 380.2f;
        private const float CompactLogoHeight = 340.0f;
        private const float CompactSpacingHeight = 4.0f;
        private const float CompactButtonHeight = 84.0f;
        private const float VanillaButtonHeight = 92.0f;
        private const float CompactGroupSpacing = 5.0f;
        private const int CompactBottomPadding = 68;
        private const float FontScaleRatio = 0.94f;

        // Curved widths matched to the concave arc of Buttons Bg for 7 buttons top-to-bottom.
        private static readonly Dictionary<string, float> CompactButtonWidths = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase)
        {
            { QuickplayObjectName, 724f },
            { "Start game", 636f },
            { "Join game", 554f },
            { "Settings", 492f },
            { "Credits", 462f },
            { "Achievements", 508f },
            { "Exit game", 592f }
        };

        private static readonly FieldInfo StartGameButtonField = AccessTools.Field(typeof(MainMenu), "startGameButton");
        private static readonly FieldInfo LobbyInitMenuField = AccessTools.Field(typeof(MainMenu), "lobbyInitializationMenu");
        private static readonly FieldInfo MainMenuButtonLabelField = AccessTools.Field(typeof(MainMenuButton), "label");
        private static readonly FieldInfo MainMenuButtonLocAdjustmentsField = AccessTools.Field(typeof(MainMenuButton), "locAdjustments");
        private static readonly FieldInfo MainMenuButtonDefaultWidthField = AccessTools.Field(typeof(MainMenuButton), "defaultWidth");
        private static readonly FieldInfo MainMenuButtonDefaultFontSizeField = AccessTools.Field(typeof(MainMenuButton), "defaultFontSize");
        private static readonly FieldInfo MainMenuButtonRectTransformField = AccessTools.Field(typeof(MainMenuButton), "rectTransform");
        private static readonly MethodInfo MainMenuButtonOnLocaleChangedMethod = AccessTools.Method(typeof(MainMenuButton), "OnLocaleChanged");
        private static readonly FieldInfo LocAdjustmentFontSizeField =
            MainMenuButtonLocAdjustmentsField?.FieldType.GetElementType() != null
                ? AccessTools.Field(MainMenuButtonLocAdjustmentsField.FieldType.GetElementType(), "fontSize")
                : null;

        private static GameObject _quickplayObject;
        private static TextMeshProUGUI[] _quickplayLabels;

        internal static void Cleanup()
        {
            if (_quickplayObject != null)
            {
                UnityEngine.Object.Destroy(_quickplayObject);
                _quickplayObject = null;
            }

            _quickplayLabels = null;
        }

        internal static void SetVisible(bool visible)
        {
            if (_quickplayObject != null && _quickplayObject.activeSelf != visible)
            {
                _quickplayObject.SetActive(visible);
                Transform parent = _quickplayObject.transform.parent;
                if (parent != null)
                {
                    SingleAxisNavigationGroup navGroup = parent.GetComponent<SingleAxisNavigationGroup>();
                    if (navGroup != null)
                    {
                        navGroup.UpdateNavigation();
                    }
                }
            }
        }

        internal static void RefreshLabel()
        {
            if (_quickplayLabels == null)
            {
                return;
            }

            string text = QuickplayLocalization.Get(QuickplayTextKey.Quickplay);
            for (int i = 0; i < _quickplayLabels.Length; i++)
            {
                if (_quickplayLabels[i] != null)
                {
                    _quickplayLabels[i].text = text;
                }
            }
        }

        internal static LobbyInitializationMenu GetLobbyInitializationMenu(MainMenu mainMenu)
        {
            if (mainMenu == null || LobbyInitMenuField == null)
            {
                return null;
            }

            return LobbyInitMenuField.GetValue(mainMenu) as LobbyInitializationMenu;
        }

        internal static void Inject(MainMenu mainMenu)
        {
            try
            {
                if (StartGameButtonField == null)
                {
                    Plugin.Log.LogError("Could not reflect MainMenu.startGameButton; skipping Quickplay button injection.");
                    return;
                }

                Button startGameButton = StartGameButtonField.GetValue(mainMenu) as Button;
                if (startGameButton == null)
                {
                    Plugin.Log.LogError("MainMenu.startGameButton was null; skipping Quickplay button injection.");
                    return;
                }

                Transform buttonsParent = startGameButton.transform.parent;
                if (buttonsParent == null)
                {
                    Plugin.Log.LogError("Start game button has no parent container; skipping Quickplay button injection.");
                    return;
                }

                // Idempotency guard per MainMenu instance.
                Transform existing = buttonsParent.Find(QuickplayObjectName);
                if (existing != null)
                {
                    _quickplayObject = existing.gameObject;
                    _quickplayLabels = existing.GetComponentsInChildren<TextMeshProUGUI>(true);
                    RefreshLabel();
                    return;
                }

                CompactExistingLayout(buttonsParent);

                int insertIndex = startGameButton.transform.GetSiblingIndex();
                GameObject quickplayObj = CreateClonedButton(mainMenu, startGameButton, buttonsParent, insertIndex);
                if (quickplayObj == null)
                {
                    return;
                }

                _quickplayObject = quickplayObj;

                RectTransform buttonsRect = buttonsParent as RectTransform;
                if (buttonsRect != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(buttonsRect);
                }

                SingleAxisNavigationGroup navGroup = buttonsParent.GetComponent<SingleAxisNavigationGroup>();
                if (navGroup != null)
                {
                    navGroup.UpdateNavigation();
                }

                MenuNavigation buttonsNav = buttonsParent.GetComponent<MenuNavigation>();
                if (buttonsNav != null && InputManager.UsingGamepad)
                {
                    buttonsNav.Reselect();
                }

                Plugin.LogDebug($"Injected Quickplay button at sibling index {insertIndex} under '{buttonsParent.name}'.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Failed to inject Quickplay main menu button: " + ex);
            }
        }

        private static GameObject CreateClonedButton(MainMenu mainMenu, Button templateButton, Transform buttonsParent, int insertIndex)
        {
            // Clone under an inactive staging parent so MainMenuButton.Awake and LocalizeStringEvent.OnEnable
            // do not run until we strip localization, clear Start game's locAdjustments, and apply compacted sizing.
            GameObject stagingParent = new GameObject("__QuickplayCloneStage");
            stagingParent.SetActive(false);

            try
            {
                GameObject clone = UnityEngine.Object.Instantiate(templateButton.gameObject, stagingParent.transform, false);
                clone.name = QuickplayObjectName;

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

                // Update visible Container/Label as well as any inactive legacy TMP children.
                float targetFontSize = 0f;
                MainMenuButton templateMmButton = templateButton.GetComponent<MainMenuButton>();
                if (templateMmButton != null
                    && MainMenuButtonDefaultFontSizeField != null
                    && MainMenuButtonDefaultFontSizeField.GetValue(templateMmButton) is float cachedDefault
                    && cachedDefault > 0f)
                {
                    targetFontSize = cachedDefault;
                }

                TextMeshProUGUI[] labels = clone.GetComponentsInChildren<TextMeshProUGUI>(true);
                string quickplayText = QuickplayLocalization.Get(QuickplayTextKey.Quickplay);
                for (int i = 0; i < labels.Length; i++)
                {
                    labels[i].text = quickplayText;
                    if (!labels[i].gameObject.activeSelf)
                    {
                        continue;
                    }

                    labels[i].textWrappingMode = TextWrappingModes.NoWrap;
                    labels[i].overflowMode = TextOverflowModes.Ellipsis;
                    labels[i].enableAutoSizing = true;
                    float maxFont = targetFontSize > 0f ? targetFontSize : labels[i].fontSize;
                    if (maxFont > 0f)
                    {
                        labels[i].fontSizeMax = maxFont;
                        labels[i].fontSizeMin = Mathf.Max(14f, maxFont * 0.6f);
                        labels[i].fontSize = maxFont;
                    }
                }

                _quickplayLabels = labels;

                RectTransform cloneRect = clone.GetComponent<RectTransform>();
                if (cloneRect != null)
                {
                    float width = CompactButtonWidths[QuickplayObjectName];
                    cloneRect.pivot = new Vector2(0f, 0.5f);
                    cloneRect.sizeDelta = new Vector2(width, CompactButtonHeight);
                }

                // Clear any serialized persistent listeners and bind Quickplay.
                Button cloneButton = clone.GetComponent<Button>();
                if (cloneButton != null)
                {
                    cloneButton.onClick = new Button.ButtonClickedEvent();
                    cloneButton.onClick.AddListener(() => QuickplayController.StartQuickplay(mainMenu));
                }

                clone.SetActive(true);
                clone.transform.SetParent(buttonsParent, false);
                clone.transform.SetSiblingIndex(insertIndex);

                return clone;
            }
            finally
            {
                UnityEngine.Object.Destroy(stagingParent);
            }
        }

        private static void CompactExistingLayout(Transform buttonsParent)
        {
            VerticalLayoutGroup vlg = buttonsParent.GetComponent<VerticalLayoutGroup>();
            if (vlg != null)
            {
                vlg.spacing = CompactGroupSpacing;
                vlg.padding.bottom = CompactBottomPadding;
            }

            for (int i = 0; i < buttonsParent.childCount; i++)
            {
                Transform child = buttonsParent.GetChild(i);
                RectTransform childRect = child as RectTransform;
                if (childRect == null)
                {
                    continue;
                }

                if (string.Equals(child.name, "Logo", StringComparison.OrdinalIgnoreCase))
                {
                    float originalHeight = childRect.sizeDelta.y > 0f ? childRect.sizeDelta.y : VanillaLogoHeight;
                    float scaleRatio = CompactLogoHeight / originalHeight;
                    childRect.sizeDelta = new Vector2(childRect.sizeDelta.x, CompactLogoHeight);

                    Transform pivotChild = child.Find("Pivot");
                    if (pivotChild != null)
                    {
                        pivotChild.localScale *= scaleRatio;
                    }

                    continue;
                }

                if (string.Equals(child.name, "Spacing", StringComparison.OrdinalIgnoreCase))
                {
                    childRect.sizeDelta = new Vector2(childRect.sizeDelta.x, CompactSpacingHeight);
                    continue;
                }

                MainMenuButton mmButton = child.GetComponent<MainMenuButton>();
                if (mmButton == null)
                {
                    continue;
                }

                float targetWidth;
                if (!CompactButtonWidths.TryGetValue(child.name, out targetWidth))
                {
                    targetWidth = childRect.sizeDelta.x;
                }

                ApplyCompactedButtonMetrics(mmButton, childRect, targetWidth, CompactButtonHeight);
            }
        }

        private static void ApplyCompactedButtonMetrics(MainMenuButton mmButton, RectTransform rectTransform, float targetWidth, float targetHeight)
        {
            bool hasAwakened = MainMenuButtonRectTransformField != null
                && MainMenuButtonRectTransformField.GetValue(mmButton) != null;

            rectTransform.sizeDelta = new Vector2(targetWidth, targetHeight);

            TextMeshProUGUI label = MainMenuButtonLabelField != null
                ? MainMenuButtonLabelField.GetValue(mmButton) as TextMeshProUGUI
                : mmButton.GetComponentInChildren<TextMeshProUGUI>(false);

            ScaleLocAdjustmentFontSizes(mmButton, FontScaleRatio);

            if (hasAwakened)
            {
                if (MainMenuButtonDefaultWidthField != null)
                {
                    MainMenuButtonDefaultWidthField.SetValue(mmButton, targetWidth);
                }

                if (MainMenuButtonDefaultFontSizeField != null
                    && MainMenuButtonDefaultFontSizeField.GetValue(mmButton) is float oldDefaultFontSize
                    && oldDefaultFontSize > 0f)
                {
                    float newDefaultFontSize = oldDefaultFontSize * FontScaleRatio;
                    MainMenuButtonDefaultFontSizeField.SetValue(mmButton, newDefaultFontSize);
                }

                MainMenuButtonOnLocaleChangedMethod?.Invoke(mmButton, null);
            }
            else if (label != null && rectTransform.sizeDelta.y < VanillaButtonHeight)
            {
                label.fontSize *= FontScaleRatio;
            }
        }

        private static void ScaleLocAdjustmentFontSizes(MainMenuButton mmButton, float ratio)
        {
            if (mmButton == null || MainMenuButtonLocAdjustmentsField == null || LocAdjustmentFontSizeField == null)
            {
                return;
            }

            Array adjustments = MainMenuButtonLocAdjustmentsField.GetValue(mmButton) as Array;
            if (adjustments == null || adjustments.Length == 0)
            {
                return;
            }

            for (int i = 0; i < adjustments.Length; i++)
            {
                object item = adjustments.GetValue(i);
                if (item != null && LocAdjustmentFontSizeField.GetValue(item) is float origSize && origSize > 0f)
                {
                    LocAdjustmentFontSizeField.SetValue(item, origSize * ratio);
                    adjustments.SetValue(item, i);
                }
            }
        }
    }
}
