using UnityEngine;

namespace UltrakillSplitscreen
{
    /// <summary>
    /// A display copy of a player's V1 body for the terminal's preview: the body in the pose the player is in (at the
    /// terminal: standing, wings out) and its seasonal hat, without scripts, animation, physics, sounds or the weapon
    /// in its hand, on the layer only preview cameras draw.
    /// </summary>
    internal static class V1Model
    {
        /// <summary>Copies <paramref name="body"/> under <paramref name="parent"/>, facing out of the screen, about <paramref name="height"/> tall.</summary>
        public static GameObject Copy(GameObject body, Transform parent, float height)
        {
            // A body nobody is looking at isn't animated (its own player never sees it): pose it now, so the copy
            // stands as the player does rather than in an old or folded-wing pose.
            if (body.TryGetComponent(out Animator animator) && animator.isActiveAndEnabled)
            {
                animator.Update(0f);
            }
            GameObject asleep = new GameObject("Splitscreen V1 model (asleep)");
            asleep.SetActive(false);
            GameObject copy = Object.Instantiate(body, asleep.transform, false);
            copy.name = "V1";
            Strip(copy);
            int layer = parent.gameObject.layer;
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = layer;
            }
            copy.transform.SetParent(parent, false);
            copy.transform.localRotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
            copy.transform.localPosition = Vector3.zero;
            copy.transform.localScale = Vector3.one;
            Fit(copy, parent, height);
            Object.Destroy(asleep);
            return copy;
        }

        private static void Strip(GameObject copy)
        {
            foreach (MonoBehaviour script in copy.GetComponentsInChildren<MonoBehaviour>(true))
            {
                Object.DestroyImmediate(script);
            }
            foreach (Component component in copy.GetComponentsInChildren<Component>(true))
            {
                // The animator would play its default (a walk, wings folded) without the script that drives it.
                if (component is Collider || component is Rigidbody || component is Joint || component is AudioSource || component is Light || component is Animator)
                {
                    Object.DestroyImmediate(component);
                }
            }
            foreach (Renderer renderer in copy.GetComponentsInChildren<Renderer>(true))
            {
                // The body and the hat it's wearing; the weapons in the hand (and the arm holding them) and any
                // effects stay hidden.
                bool keep = renderer.name == "v1_mdl" || renderer.transform.parent != null && renderer.transform.parent.name.StartsWith("Seasonal Hats");
                renderer.enabled = keep;
                if (renderer is SkinnedMeshRenderer skinned)
                {
                    skinned.updateWhenOffscreen = true;
                }
            }
        }

        /// <summary>Scales and centres the copy so its body takes most of <paramref name="height"/> (in the parent's units), with room for the wings.</summary>
        private static void Fit(GameObject copy, Transform parent, float height)
        {
            SkinnedMeshRenderer mesh = V1Colors.BodyOf(copy) as SkinnedMeshRenderer;
            if (mesh == null || mesh.sharedMesh == null)
            {
                return;
            }
            Bounds local = mesh.sharedMesh.bounds;
            Matrix4x4 toParent = parent.worldToLocalMatrix * mesh.transform.localToWorldMatrix;
            Vector3 min = Vector3.positiveInfinity;
            Vector3 max = Vector3.negativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 point = toParent.MultiplyPoint3x4(corner);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
            float size = max.y - min.y;
            if (size <= 0f)
            {
                return;
            }
            float scale = height * 0.62f / size;
            copy.transform.localScale = Vector3.one * scale;
            copy.transform.localPosition = -(min + max) * 0.5f * scale;
        }
    }
}
