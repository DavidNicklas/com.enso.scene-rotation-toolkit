using UnityEditor;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.UIElements;
using PopupWindow = UnityEditor.PopupWindow;

namespace SceneRotationToolkit.Editor
{
    [EditorToolbarElement(ID, typeof(SceneView))]
    public class SRT_DebugSettingsMenu : EditorToolbarDropdownToggle
    {
        public const string ID = "SceneRotation/SettingsMenu";

        public SRT_DebugSettingsMenu()
        {
            UpdateIcon();
            tooltip = "Toggle Debug Infos";

            this.RegisterValueChangedCallback(OnToggleChanged);
            // The element owns dropdownClicked, so it never needs to be removed.
            dropdownClicked += OnDropdownClicked;

            RegisterCallback<AttachToPanelEvent>(_ => OnAttach());
            RegisterCallback<DetachFromPanelEvent>(_ => SRT_SceneViewState.onChanged -= Sync);
            Sync();
        }

        private void OnAttach()
        {
            SRT_SceneViewState.onChanged -= Sync;
            SRT_SceneViewState.onChanged += Sync;
            Sync();
        }

        private void Sync()
        {
            SetValueWithoutNotify(SRT_SceneViewState.DebugMode);
            SRT_DebugHUD.Toggle(SRT_SceneViewState.DebugMode);
            UpdateIcon();
        }

        private void OnToggleChanged(ChangeEvent<bool> evt)
        {
            SRT_SceneViewState.ToggleDebugMode();
            SRT_DebugHUD.Toggle(evt.newValue);
            UpdateIcon();
        }

        private void OnDropdownClicked()
        {
            // Event.current can be null inside a UI Toolkit callback, so anchor the popup to the button itself
            PopupWindow.Show(worldBound, new SRT_DebugSettingsPopup());
        }

        private void UpdateIcon()
        {
            var debugIcon = value ? EditorGUIUtility.IconContent("debug On").image as Texture2D
                : EditorGUIUtility.IconContent("d_debug").image as Texture2D;
            icon = debugIcon;
        }
    }
}
