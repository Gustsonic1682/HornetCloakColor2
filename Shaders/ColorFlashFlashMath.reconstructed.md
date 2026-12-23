# Sprites/Default-ColorFlash — reconstructed flash math

Source: LZ4-decompressed `compressedBlob` from Silksong `shaders_assets_all.bundle`,
96 DXBC variants carved and decompiled with 3Dmigoto `cmd_Decompiler` (2026-07-17).

Artifacts: `CloakMasks/_analysis/colorflash_dump/subprograms/`

## Runtime contract (confirmed via SpriteFlash + GMS)

- Property names: `_FlashAmount`, `_FlashColor` (PascalCase)
- Written by `SpriteFlash.SetParams` via MaterialPropertyBlock
- GMS body original shader: `Sprites/Default-ColorFlash`

## Keyword set (from SerializedShader)

`PIXELSNAP_ON`, `RECOLOUR`, `BLACKTHREAD`, `MASKING_SPRITE`, `CAN_HUESHIFT`,
`IS_CHARACTER`, `IS_HERO`, `CAN_DESATURATE`, `CAN_LERP_AMBIENT`, `LOCAL_SPACE_X/Y`,
plus stereo variants.

## Flash blend (simplest pixel variant, e.g. dxbc_088)

After sampling `_MainTex` and optional HSV/`CAN_HUESHIFT` path, with vertex color `v1`:

```hlsl
float4 tex = tex2D(_MainTex, uv);
float3 baseRgb = /* after optional hue-shift etc */ tex.rgb;
baseRgb *= v1.rgb;                    // vertex tint
float3 flashed = lerp(baseRgb, _FlashColor.rgb, _FlashAmount);
float alpha = tex.a * v1.a;
return float4(flashed * alpha, alpha); // premultiplied alpha out
```

Decompiled form (cb0[3] ≈ `_FlashColor`, cb0[4].x ≈ `_FlashAmount`):

```hlsl
// r2 = sampled tex (possibly hue-shifted into rgb)
// v1 = vertex COLOR
r0.xyz = -r2.xyz * v1.xyz + cb0[3].xyz;       // flashColor - (tex*vert)
r1.xyzw = v1.xyzw * r2.xyzw;                  // base = tex * vert
r0.xyz = cb0[4].xxx * r0.xyz + r1.xyz;        // lerp(base, flashColor, amount)
o0.xyz = r0.xyz * r1.www;                     // premultiply
o0.w = r1.w;
```

## Hero lighting in Silksong build 33404

In Tut_01, the hero's ColorFlash material enables both `IS_CHARACTER` and
`IS_HERO`. Its Windows fragment program (blob 98) matches the earlier
`dxbc_051` program byte for byte. The unlit example above omits this lighting.

1. Multiply the vertex color by `_Color` and, for heroes and characters,
   `_CharacterTintColor`. The game can supply the latter through a property block.
2. Recolor masked texels and multiply by the interpolated tint.
3. For heroes, blend 40% toward RGB multiplied by `UNITY_LIGHTMODEL_AMBIENT.rgb`.
   Unity already doubles `glstate_lightmodel_ambient` in this macro. Other characters
   use 50% or their authored `_AmbientLerp` when `CAN_LERP_AMBIENT` is enabled.
4. Apply the scene global `_HeroDesaturation` to heroes. Keep it out of the
   material Properties block so scene changes reach existing clones. Apply
   `_Desaturation` separately for `CAN_DESATURATE`. Each step blends toward
   `saturate(dot(rgb, float3(0.22, 0.707, 0.071)))`.
5. Apply the hit flash, premultiply by alpha, and use `Blend One OneMinusSrcAlpha`.

The game also contains specialized variants for effects such as black thread,
contrast and hue shift. This reconstruction targets the normal hero lighting path.

## In-game regression check

Freeze an idle frame in Tut_01. Capture Default, a custom preset, and the same
preset with the renderer's `_Strength` set to zero. At zero strength compare the
whole sprite with Default, including antialiased edges. At full strength compare
the head and verify the cloak changes. Repeat with a nonzero flash amount,
a character tint override and a nonzero global hero desaturation. Restore the
original settings before resuming gameplay.
