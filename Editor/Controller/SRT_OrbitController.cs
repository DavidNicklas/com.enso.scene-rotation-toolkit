using UnityEditor;
using UnityEngine;

namespace SceneRotationToolkit.Editor
{
    public class SRT_OrbitController
    {
        private int activeControlId;
        private float yawSign = 1f;
        private const float SENSITIVITY = 0.003f * Mathf.Rad2Deg;

        public bool IsActive { get; private set; }

        public bool IsRelevant(Event e)
        {
            // While orbiting every event matters, otherwise releasing Alt before the mouse would leave the orbit stuck
            if (IsActive) return true;

            return e.alt && e.button == 0 &&
                   (e.type == EventType.Layout || e.type == EventType.MouseDown);
        }

        public void Handle(SceneView sv, Event e, int controlId)
        {
            // During layout, declare "if orbit happens, route events to this class"
            if (e.type == EventType.Layout)
            {
                HandleUtility.AddDefaultControl(controlId);
                return;
            }

            if (!IsActive)
            {
                // If another control is actively dragging -> don't fight it
                if (GUIUtility.hotControl != 0) return;

                if (IsStart(e)) Begin(sv, e, controlId);
                return;
            }

            // Someone else took over the mouse (e.g. focus loss) -> end cleanly
            if (GUIUtility.hotControl != activeControlId)
            {
                End(null);
                return;
            }

            if (IsEnd(e))
            {
                End(e);
                return;
            }

            if (IsDrag(e))
            {
                PerformOrbit(sv, e);
                ToolUtility.SetTool(Tool.View, ViewTool.Orbit);
                e.Use();
                sv.Repaint();
            }
        }

        private static bool IsStart(Event e) => e.type == EventType.MouseDown && e.alt && !e.shift && e.button == 0;
        private static bool IsDrag(Event e)  => e.type == EventType.MouseDrag && e.button == 0;

        private static bool IsEnd(Event e)
        {
            // Mouse released (also outside the Scene View) or Alt released
            if (e.rawType == EventType.MouseUp && e.button == 0) return true;
            if ((e.isMouse || e.isKey) && !e.alt) return true;
            return false;
        }

        private void Begin(SceneView sv, Event e, int controlId)
        {
            IsActive = true;
            activeControlId = controlId;
            GUIUtility.hotControl = controlId;

            UpdateYawSign(sv);
            ToolUtility.StoreCurrentToolState();
            EditorGUIUtility.SetWantsMouseJumping(1);
            e.Use();
        }

        private void End(Event e)
        {
            IsActive = false;

            if (GUIUtility.hotControl == activeControlId)
                GUIUtility.hotControl = 0;

            ToolUtility.RestorePreviousToolState();
            EditorGUIUtility.SetWantsMouseJumping(0);

            // Only swallow the mouse release itself, an Alt key-up should still reach Unity
            if (e != null && e.rawType == EventType.MouseUp) e.Use();
        }

        private void PerformOrbit(SceneView sv, Event e)
        {
            Quaternion rot = sv.rotation;

            Vector3 sceneUp = SceneViewCameraUtility.GetSceneUp(SRT_SceneViewState.SceneZRotation);

            // Pitch around camera-local right
            rot = Quaternion.AngleAxis(e.delta.y * SENSITIVITY, sv.camera.transform.right) * rot;

            // Yaw around sceneUp with sign flip
            rot = Quaternion.AngleAxis(yawSign * e.delta.x * SENSITIVITY, sceneUp) * rot;

            SceneViewCameraUtility.ClearPendingRotation();
            sv.rotation = rot;
        }

        private void UpdateYawSign(SceneView sv)
        {
            Vector3 sceneUp = SceneViewCameraUtility.GetSceneUp(SRT_SceneViewState.SceneZRotation);

            yawSign = Mathf.Sign(Vector3.Dot(sv.rotation * Vector3.up, sceneUp));
            if (Mathf.Approximately(yawSign, 0f)) yawSign = 1f;
        }
    }
}
