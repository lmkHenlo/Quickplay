using System;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;

namespace Quickplay
{
    internal static class MenuButtonHelper
    {
        private static readonly FieldInfo LabelField = AccessTools.Field(typeof(MainMenuButton), "label");
        private static readonly FieldInfo LocAdjustmentsField = AccessTools.Field(typeof(MainMenuButton), "locAdjustments");
        private static readonly FieldInfo DefaultWidthField = AccessTools.Field(typeof(MainMenuButton), "defaultWidth");
        private static readonly FieldInfo DefaultFontSizeField = AccessTools.Field(typeof(MainMenuButton), "defaultFontSize");
        private static readonly FieldInfo RectTransformField = AccessTools.Field(typeof(MainMenuButton), "rectTransform");
        private static readonly MethodInfo OnLocaleChangedMethod = AccessTools.Method(typeof(MainMenuButton), "OnLocaleChanged");
        private static readonly FieldInfo LocAdjustmentFontSizeField =
            LocAdjustmentsField?.FieldType.GetElementType() != null
                ? AccessTools.Field(LocAdjustmentsField.FieldType.GetElementType(), "fontSize")
                : null;

        internal static bool HasAwakened(MainMenuButton mmButton)
        {
            return mmButton != null
                && RectTransformField != null
                && RectTransformField.GetValue(mmButton) != null;
        }

        internal static TMP_Text GetLabel(Button button, MainMenuButton mmButton)
        {
            if (mmButton != null && LabelField != null)
            {
                TMP_Text label = LabelField.GetValue(mmButton) as TMP_Text;
                if (label != null)
                {
                    return label;
                }
            }

            return button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
        }

        internal static TextMeshProUGUI GetMainMenuLabel(MainMenuButton mmButton)
        {
            if (mmButton == null)
            {
                return null;
            }

            if (LabelField != null)
            {
                TextMeshProUGUI label = LabelField.GetValue(mmButton) as TextMeshProUGUI;
                if (label != null)
                {
                    return label;
                }
            }

            return mmButton.GetComponentInChildren<TextMeshProUGUI>(false);
        }

        internal static float GetDefaultFontSize(MainMenuButton mmButton)
        {
            if (mmButton != null
                && DefaultFontSizeField != null
                && DefaultFontSizeField.GetValue(mmButton) is float cached
                && cached > 0f)
            {
                return cached;
            }

            return 0f;
        }

        internal static void SetDefaultFontSize(MainMenuButton mmButton, float fontSize)
        {
            if (mmButton != null && DefaultFontSizeField != null)
            {
                DefaultFontSizeField.SetValue(mmButton, fontSize);
            }
        }

        internal static void SetDefaultWidth(MainMenuButton mmButton, float width)
        {
            if (mmButton != null && DefaultWidthField != null)
            {
                DefaultWidthField.SetValue(mmButton, width);
            }
        }

        internal static void InvokeOnLocaleChanged(MainMenuButton mmButton)
        {
            if (mmButton != null && OnLocaleChangedMethod != null)
            {
                OnLocaleChangedMethod.Invoke(mmButton, null);
            }
        }

        internal static void ClearLocAdjustments(MainMenuButton mmButton)
        {
            if (mmButton == null || LocAdjustmentsField == null)
            {
                return;
            }

            Type elemType = LocAdjustmentsField.FieldType.GetElementType();
            if (elemType != null)
            {
                LocAdjustmentsField.SetValue(mmButton, Array.CreateInstance(elemType, 0));
            }
        }

        internal static float[] CaptureLocAdjustmentFontSizes(MainMenuButton mmButton)
        {
            if (mmButton == null || LocAdjustmentsField == null || LocAdjustmentFontSizeField == null)
            {
                return null;
            }

            Array adjustments = LocAdjustmentsField.GetValue(mmButton) as Array;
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

        internal static void ScaleLocAdjustmentFontSizes(MainMenuButton mmButton, float ratio)
        {
            if (mmButton == null || LocAdjustmentsField == null || LocAdjustmentFontSizeField == null)
            {
                return;
            }

            Array adjustments = LocAdjustmentsField.GetValue(mmButton) as Array;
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

        internal static void ApplyScaledLocAdjustmentFontSizes(MainMenuButton mmButton, float[] originalSizes, float ratio)
        {
            if (mmButton == null || originalSizes == null || LocAdjustmentsField == null || LocAdjustmentFontSizeField == null)
            {
                return;
            }

            Array adjustments = LocAdjustmentsField.GetValue(mmButton) as Array;
            if (adjustments == null)
            {
                return;
            }

            int len = Math.Min(adjustments.Length, originalSizes.Length);
            for (int i = 0; i < len; i++)
            {
                float origLocSize = originalSizes[i];
                if (origLocSize > 0f)
                {
                    object item = adjustments.GetValue(i);
                    if (item != null)
                    {
                        LocAdjustmentFontSizeField.SetValue(item, origLocSize * ratio);
                        adjustments.SetValue(item, i);
                    }
                }
            }
        }

        internal static GameObject CloneButtonStaged(
            GameObject template,
            string cloneName,
            string stagingName,
            Transform targetParent,
            int insertIndex,
            bool activateClone,
            Action<GameObject, Button> configureClone)
        {
            // Clone under an inactive staging parent so LocalizeStringEvent and MainMenuButton.Awake do not run
            // until vanilla localization and template locAdjustments are stripped and custom sizing is applied.
            GameObject stagingParent = new GameObject(stagingName);
            stagingParent.SetActive(false);

            try
            {
                GameObject clone = UnityEngine.Object.Instantiate(template, stagingParent.transform, false);
                clone.name = cloneName;

                LocalizeStringEvent[] locEvents = clone.GetComponentsInChildren<LocalizeStringEvent>(true);
                for (int i = 0; i < locEvents.Length; i++)
                {
                    UnityEngine.Object.DestroyImmediate(locEvents[i]);
                }

                ClearLocAdjustments(clone.GetComponent<MainMenuButton>());

                Button cloneButton = clone.GetComponent<Button>();
                if (cloneButton != null)
                {
                    cloneButton.onClick = new Button.ButtonClickedEvent();
                }

                configureClone?.Invoke(clone, cloneButton);

                clone.SetActive(activateClone);
                clone.transform.SetParent(targetParent, false);
                clone.transform.SetSiblingIndex(insertIndex);
                return clone;
            }
            finally
            {
                UnityEngine.Object.Destroy(stagingParent);
            }
        }

        internal static void ConfigureSingleLineAutoSize(
            TMP_Text label,
            float maxFontSize,
            float minScaleRatio,
            float absoluteMinFontSize)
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
                label.fontSizeMin = Mathf.Max(absoluteMinFontSize, maxFontSize * minScaleRatio);
                label.fontSize = maxFontSize;
            }
        }
    }
}
