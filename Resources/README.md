# Generated shader bundles

Follow the [Unity CLI shader build guide](../Shaders/README.md) from the repo root. It generates these Git-ignored files from [CloakHueShift.shader](../Shaders/CloakHueShift.shader).

- `Resources/windows/cloakshader.bundle`
- `Resources/linux/cloakshader.bundle`
- `Resources/mac/cloakshader.bundle`

Rebuild the mod after replacing the bundles. MSBuild embeds them in `HornetCloakColor.dll`. Thunderstore packaging requires all three. A development build with `-p:SkipThunderstorePack=true` can omit bundles, and keeps the original materials if the runtime shader is missing or unsupported.
