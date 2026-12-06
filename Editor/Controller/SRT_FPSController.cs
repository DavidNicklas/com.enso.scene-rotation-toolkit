using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace SceneRotationToolkit.Editor
{
    public class SRT_FPSController
    {
        public bool IsActive { get; private set; }

        private SceneView activeView;
        private int activeControlId;

        private bool wKey, aKey, sKey, dKey, qKey, eKey, shiftKey;

        // True once the right-click turned into a fly/look; a plain right-click is left to Unity (context menu)
        private bool usedForNavigation;

        private Quaternion rot;
        private double lastTime;
        private Vector3 moveDir;

        private const float MOUSE_SENSITIVITY = 0.003f * Mathf.Rad2Deg;
        private const float BASE_SPEED = 4.0f;
        private const float SHIFT_MULTIPLIER = 3.0f;
        private const float THRESHOLD = 0.0001f;
        private const float SCROLL_SPEED_STEP = 0.03f;

        // Used when "Camera Acceleration" is enabled in the Scene View camera settings
        private const float ACCEL_RAMP_TIME = 1.3f;
        private const float ACCEL_MAX_MULT = 8.0f;
        private const float ACCEL_DECAY_TIME = 0.15f;
        private float accelT;

        // Used when "Camera Easing" is enabled in the Scene View camera settings
        private float easeT;

        public bool IsRelevant(Event e)
        {
            // While flying every event matters, so the fly mode always ends cleanly
            if (IsActive) return true;

            return e.type == EventType.MouseDown && e.button == 1 && !e.alt;
        }

        public bool Handle(SceneView sv, Event e, int controlId)
        {
            if (!IsActive)
            {
                if (e.type == EventType.MouseDown && e.button == 1 && !e.alt && GUIUtility.hotControl == 0)
                {
                    StartFPSMode(sv, controlId);
                    e.Use();
                    sv.Repaint();
                    return true;
                }

                return false;
            }

            // Events of other Scene Views are not ours while flying in this one
            if (sv != activeView) return false;

            if (e.type == EventType.Layout)
            {
                HandleUtility.AddDefaultControl(controlId);
                return true;
            }

            // Someone else took over the mouse -> end cleanly
            if (GUIUtility.hotControl != activeControlId)
            {
                End();
                return false;
            }

            // Mouse released, also when released outside the Scene View
            if (e.rawType == EventType.MouseUp && e.button == 1)
            {
                bool wasNavigation = usedForNavigation;
                End();

                // A plain right-click (no look, no movement) is passed on, so Unity can open its context menu
                if (wasNavigation) e.Use();
                sv.Repaint();
                return wasNavigation;
            }

            if (e.type == EventType.KeyDown || e.type == EventType.KeyUp)
            {
                if (IsMovementKey(e))
                {
                    UpdateKeyState(e);
                    if (e.type == EventType.KeyDown) usedForNavigation = true;
                    e.Use();
                    sv.Repaint();
                }

                return true;
            }

            if (e.type == EventType.ScrollWheel)
            {
                AdjustSpeed(sv, e);
                usedForNavigation = true;
                e.Use();
                return true;
            }

            if (e.type == EventType.MouseDrag && e.button == 1)
            {
                usedForNavigation = true;
                ToolUtility.SetTool(Tool.View, ViewTool.FPS);
                ApplyMouseLook(sv, e);
                return true;
            }

            return true;
        }

        private static bool IsMovementKey(Event e)
        {
            return e.keyCode switch
            {
                KeyCode.W or KeyCode.A or KeyCode.S or KeyCode.D or KeyCode.Q or KeyCode.E or KeyCode.LeftShift
                    or KeyCode.RightShift => true,
                _ => false
            };
        }

        private void UpdateKeyState(Event e)
        {
            bool down = e.type == EventType.KeyDown;

            switch (e.keyCode)
            {
                case KeyCode.W: wKey = down; break;
                case KeyCode.A: aKey = down; break;
                case KeyCode.S: sKey = down; break;
                case KeyCode.D: dKey = down; break;
                case KeyCode.Q: qKey = down; break;
                case KeyCode.E: eKey = down; break;
                case KeyCode.LeftShift:
                case KeyCode.RightShift:
                    shiftKey = down;
                    break;
            }
        }

        private void StartFPSMode(SceneView sv, int controlId)
        {
            if (IsActive) return;

            IsActive = true;
            activeView = sv;
            activeControlId = controlId;
            usedForNavigation = false;

            GUIUtility.hotControl = controlId;

            ToolUtility.StoreCurrentToolState();
            ToolUtility.SetTool(Tool.View, ViewTool.FPS);
            EditorGUIUtility.SetWantsMouseJumping(1);

            SceneViewCameraUtility.ClearPendingRotation();
            rot = sv.rotation;

            lastTime = EditorApplication.timeSinceStartup;
            accelT = 0f;
            easeT = 0f;
            moveDir = Vector3.zero;

            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        private void End()
        {
            if (!IsActive) return;

            IsActive = false;

            if (GUIUtility.hotControl == activeControlId)
                GUIUtility.hotControl = 0;

            EditorGUIUtility.SetWantsMouseJumping(0);
            ToolUtility.RestorePreviousToolState();

            wKey = aKey = sKey = dKey = qKey = eKey = shiftKey = false;
            accelT = 0f;
            easeT = 0f;
            activeView = null;

            EditorApplication.update -= Tick;
        }

        private void Tick()
        {
            if (!IsActive) return;

            // The mouse-up can get lost (Alt-Tab, window closed, focus moved) -> never keep flying on our own
            var sv = activeView;
            if (sv == null || !InternalEditorUtility.isApplicationActive || EditorWindow.focusedWindow != sv)
            {
                End();
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            float dt = (float)(now - lastTime);
            lastTime = now;
            if (dt <= 0f) return;

            var settings = sv.cameraSettings;
            Vector3 sceneUp = SceneViewCameraUtility.GetSceneUp(SRT_SceneViewState.SceneZRotation);

            Vector3 forward = sv.camera.transform.forward;
            Vector3 right = sv.camera.transform.right;

            Vector3 dir = Vector3.zero;
            if (wKey) dir += forward;
            if (sKey) dir -= forward;
            if (dKey) dir += right;
            if (aKey) dir -= right;
            if (eKey) dir += sceneUp;
            if (qKey) dir -= sceneUp;

            bool hasInput = dir.sqrMagnitude >= THRESHOLD;
            if (hasInput) moveDir = dir.normalized;

            // Easing: smooth start and stop, like Unity's "Camera Easing" setting
            float easeStep = settings.easingEnabled && settings.easingDuration > 0f ? dt / settings.easingDuration : 1f;
            easeT = Mathf.MoveTowards(easeT, hasInput ? 1f : 0f, easeStep);

            // Acceleration: speed builds up while moving, like Unity's "Camera Acceleration" setting
            if (settings.accelerationEnabled && hasInput)
                accelT = Mathf.Clamp01(accelT + dt / ACCEL_RAMP_TIME);
            else if (!hasInput)
                accelT = Mathf.Clamp01(accelT - dt / ACCEL_DECAY_TIME);
            else
                accelT = 0f;

            if (easeT <= 0f) return;

            float shiftMul = shiftKey ? SHIFT_MULTIPLIER : 1f;
            float accelMul = Mathf.Lerp(1f, ACCEL_MAX_MULT, accelT);
            float easeMul = Mathf.SmoothStep(0f, 1f, easeT);
            float speed = BASE_SPEED * settings.speed * shiftMul * accelMul * easeMul;

            // Keep camera position fixed while adjusting pivot
            Vector3 camPos = sv.camera.transform.position;
            float dist = Vector3.Distance(sv.pivot, camPos);
            if (dist < THRESHOLD) dist = THRESHOLD;

            camPos += moveDir * speed * dt;

            sv.rotation = rot;
            sv.pivot = camPos + (rot * Vector3.forward) * dist;

            sv.Repaint();
        }

        private void AdjustSpeed(SceneView sv, Event e)
        {
            // Like Unity: scrolling while flying changes the camera speed instead of zooming
            var settings = sv.cameraSettings;
            float factor = 1f - e.delta.y * SCROLL_SPEED_STEP;
            settings.speed = Mathf.Clamp(settings.speed * factor, settings.speedMin, settings.speedMax);

            sv.ShowNotification(new GUIContent($"Camera speed: {settings.speed:0.##}"), 0.5f);
        }

        private void ApplyMouseLook(SceneView sv, Event e)
        {
            // Cache camera world position so we can keep it fixed
            Vector3 camPos = sv.camera.transform.position;
            float dist = Vector3.Distance(sv.pivot, camPos);
            if (dist < THRESHOLD) dist = THRESHOLD;

            Vector3 sceneUp = SceneViewCameraUtility.GetSceneUp(SRT_SceneViewState.SceneZRotation);

            // Yaw around sceneUp (mouse X)
            rot = Quaternion.AngleAxis(e.delta.x * MOUSE_SENSITIVITY, sceneUp) * rot;

            // Pitch around local right axis
            rot = Quaternion.AngleAxis(e.delta.y * MOUSE_SENSITIVITY, sv.camera.transform.right) * rot;

            sv.rotation = rot;
            sv.pivot = camPos + (rot * Vector3.forward) * dist;

            e.Use();
            sv.Repaint();
        }
    }
}
