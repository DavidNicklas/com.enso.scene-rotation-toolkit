using UnityEditor;
using UnityEngine;

namespace SceneRotationToolkit.Editor
{
    /// <summary>
    /// Keeps new objects on the Z = 0 plane while the toolkit's fake 2D mode is active,
    /// like Unity's own 2D mode does (which the toolkit has to keep off to allow the rotated view).
    /// </summary>
    [InitializeOnLoad]
    public static class SRT_2DPlacement
    {
        private const float Z_PLANE = 0f;

        static SRT_2DPlacement()
        {
            // Placement of objects dragged into the Scene View (preview while dragging and the final drop)
            HandleUtility.placeObjectCustomPasses += PlaceOnZPlane;

            // Safety net for everything else that creates objects (create menu, paste, scripts, ...)
            ObjectChangeEvents.changesPublished += OnChangesPublished;

            AssemblyReloadEvents.beforeAssemblyReload += Cleanup;
        }

        private static void Cleanup()
        {
            HandleUtility.placeObjectCustomPasses -= PlaceOnZPlane;
            ObjectChangeEvents.changesPublished -= OnChangesPublished;
            AssemblyReloadEvents.beforeAssemblyReload -= Cleanup;
        }

        private static bool IsFake2DActive => SRT_SceneViewState.EnableTool && SRT_SceneViewState.Is2DMode;

        /// <summary>
        /// Intersects the mouse ray with the Z = 0 plane, so dragged-in objects land on it
        /// </summary>
        private static bool PlaceOnZPlane(Vector2 guiPosition, out Vector3 position, out Vector3 normal)
        {
            position = default;
            normal = Vector3.back; // faces the camera, which looks along +Z in fake 2D

            if (!IsFake2DActive) return false;

            Ray ray = HandleUtility.GUIPointToWorldRay(guiPosition);
            if (Mathf.Abs(ray.direction.z) < 0.0001f) return false;

            // Raycast also reports the distance when the plane is behind the ray origin (as a negative value),
            // the point on the plane is valid either way
            var plane = new Plane(Vector3.forward, new Vector3(0f, 0f, Z_PLANE));
            plane.Raycast(ray, out float enter);

            position = ray.GetPoint(enter);
            position.z = Z_PLANE;
            return true;
        }

        private static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            if (!IsFake2DActive) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            for (int i = 0; i < stream.length; i++)
            {
                if (stream.GetEventType(i) != ObjectChangeKind.CreateGameObjectHierarchy) continue;

                stream.GetCreateGameObjectHierarchyEvent(i, out var data);
                if (FindObject(data.instanceId) is GameObject go)
                    SnapToZPlane(go.transform);
            }
        }

        private static Object FindObject(int instanceId)
        {
#if UNITY_6000_3_OR_NEWER
            // InstanceIDToObject is obsolete since Unity 6.3, the int converts implicitly to an EntityId
            return EditorUtility.EntityIdToObject(instanceId);
#else
            return EditorUtility.InstanceIDToObject(instanceId);
#endif
        }

        private static void SnapToZPlane(Transform t)
        {
            // UI elements are positioned by their canvas and layout, leave them alone
            if (t is RectTransform) return;

            Vector3 position = t.position;
            if (Mathf.Approximately(position.z, Z_PLANE)) return;

            Undo.RecordObject(t, "Snap To Z = 0");
            position.z = Z_PLANE;
            t.position = position;
        }
    }
}
