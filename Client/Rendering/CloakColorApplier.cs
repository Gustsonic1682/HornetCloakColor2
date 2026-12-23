using HornetCloakColor.Shared;
using UnityEngine;

namespace HornetCloakColor.Client
{
    internal static class CloakColorApplier
    {
        internal static void ApplyLocal(HeroController? hero, CloakAppearance appearance)
        {
            if (hero != null)
                CloakRecolor.AttachOrUpdate(hero.gameObject, appearance);

            CloakSceneScanner.SetAppearance(appearance);
            CloakSpriteRendererTint.SetAppearance(appearance);
        }

        internal static void ApplyRemote(GameObject body, CloakNetAppearance appearance) =>
            CloakRecolor.AttachOrUpdate(body, CloakAppearance.FromNetwork(appearance), remote: true);
    }
}
