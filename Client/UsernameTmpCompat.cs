using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using HornetCloakColor.Shared;

namespace HornetCloakColor.Client
{
    /// <summary>
    /// SSMP is compiled against the game's TextMeshPro type; our plugin may reference a different TMPro
    /// assembly identity. Resolve username labels and colors without tying to one TextMeshPro CLR type.
    /// </summary>
    internal static class UsernameTmpCompat
    {
        private static readonly BindingFlags PropFlags =
            BindingFlags.Public | BindingFlags.Instance;

        private static readonly List<Transform> TransformScratch = new();

        /// <summary>First component named <c>TextMeshPro</c> on the Username object under <paramref name="root"/>.</summary>
        internal static Component? FindUnderHero(GameObject root)
        {
            TransformScratch.Clear();
            root.GetComponentsInChildren(true, TransformScratch);
            for (var i = 0; i < TransformScratch.Count; i++)
            {
                var tr = TransformScratch[i];
                if (tr != null && tr.name == SsmpSceneNames.UsernameObjectName)
                    return FindOnGameObject(tr.gameObject);
            }

            return null;
        }

        internal static Component? FindOnGameObject(GameObject usernameObject)
        {
            foreach (var comp in usernameObject.GetComponents<Component>())
            {
                if (comp != null && comp.GetType().Name == "TextMeshPro") return comp;
            }

            return null;
        }

        internal static void SetColor(Component? tmp, Color color)
        {
            if (tmp == null) return;
            var pi = tmp.GetType().GetProperty("color", PropFlags, null, typeof(Color), Type.EmptyTypes, null);
            pi?.SetValue(tmp, color, null);
        }
    }
}
