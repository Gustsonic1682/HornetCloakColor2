using System.Collections.Generic;
using HornetCloakColor.Client;
using HornetCloakColor.Shared;
using Xunit;

namespace HornetCloakColor.Tests
{
    public class MaterialLifecycleTests
    {
        private sealed class FakeMaterial
        {
            public string Name { get; }
            public bool Alive { get; set; } = true;
            public FakeMaterial(string name) => Name = name;
        }

        [Fact]
        public void DecideIntent_DefaultColorAlwaysRestoresVanilla()
        {
            Assert.Equal(
                CloakApplyIntent.RestoreVanilla,
                CloakMaterialPool<FakeMaterial>.DecideIntent(CloakColor.Default, hasCloakShader: true, hasMask: true));
            Assert.Equal(
                CloakApplyIntent.RestoreVanilla,
                CloakMaterialPool<FakeMaterial>.DecideIntent(CloakColor.Default, hasCloakShader: false, hasMask: false));
        }

        [Fact]
        public void DecideIntent_UnmaskedRendererRestoresVanillaWithoutCloning()
        {
            var color = new CloakColor(56, 170, 90);
            Assert.Equal(
                CloakApplyIntent.RestoreVanilla,
                CloakMaterialPool<FakeMaterial>.DecideIntent(color, hasCloakShader: true, hasMask: false));
            Assert.Equal(
                CloakApplyIntent.ApplyCloakShader,
                CloakMaterialPool<FakeMaterial>.DecideIntent(color, hasCloakShader: true, hasMask: true));
            Assert.Equal(
                CloakApplyIntent.ApplyVertexTint,
                CloakMaterialPool<FakeMaterial>.DecideIntent(color, hasCloakShader: false, hasMask: false));
        }

        [Fact]
        public void MaterialPool_ReusesClonesAcrossRepeatedAtlasSwapsWithoutLeaking()
        {
            var pool = new CloakMaterialPool<FakeMaterial>();
            var atlas0 = new FakeMaterial("atlas0");
            var atlas1 = new FakeMaterial("atlas1");
            var atlas2 = new FakeMaterial("atlas2");

            var createdCount = 0;
            FakeMaterial Factory(FakeMaterial src)
            {
                createdCount++;
                return new FakeMaterial($"{src.Name} (CloakRecolor)");
            }

            // Simulate 500 animation atlas switches (atlas0 -> atlas1 -> atlas2 -> atlas0 ...)
            FakeMaterial? firstClone0 = null;
            for (var i = 0; i < 500; i++)
            {
                var src = (i % 3) switch { 0 => atlas0, 1 => atlas1, _ => atlas2 };
                var maskId = 100 + (i % 3);
                var clone = pool.GetOrCreateClone(src, maskId, Factory, m => m.Alive);
                if (i == 0) firstClone0 = clone;
                if (i % 3 == 0) Assert.Same(firstClone0, clone);

                Assert.True(pool.TryGetSourceMaterial(clone, out var resolvedSrc));
                Assert.Same(src, resolvedSrc);
            }

            // Only 3 material clones created across 500 atlas swaps (was 500 leaked clones before!).
            Assert.Equal(3, createdCount);
            Assert.Equal(3, pool.Count);

            var destroyed = new List<FakeMaterial>();
            pool.DestroyAll(m => { m.Alive = false; destroyed.Add(m); }, m => m.Alive);

            Assert.Equal(3, destroyed.Count);
            Assert.Equal(0, pool.Count);
        }

        [Fact]
        public void MaterialPool_PrunesClonesWhenSourceMaterialIsDestroyed()
        {
            var pool = new CloakMaterialPool<FakeMaterial>();
            var sceneAtlas = new FakeMaterial("sceneAtlas");
            var persistentAtlas = new FakeMaterial("KnightAtlas");

            var c1 = pool.GetOrCreateClone(sceneAtlas, 1, s => new FakeMaterial(s.Name + " clone"), m => m.Alive);
            var c2 = pool.GetOrCreateClone(persistentAtlas, 2, s => new FakeMaterial(s.Name + " clone"), m => m.Alive);

            // Simulate scene unload destroying sceneAtlas
            sceneAtlas.Alive = false;
            var destroyed = new List<FakeMaterial>();
            pool.PruneDead(m => m.Alive, m => { m.Alive = false; destroyed.Add(m); });

            Assert.Single(destroyed);
            Assert.Same(c1, destroyed[0]);
            Assert.Equal(1, pool.Count);
            Assert.True(c2.Alive);
            Assert.True(pool.TryGetSourceMaterial(c2, out var src2));
            Assert.Same(persistentAtlas, src2);
        }
    }
}
