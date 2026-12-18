using System;
using GameArchitecture;
using UnityEngine;

namespace DlcMercenaries
{
    public enum MercenaryOrbKind
    {
        TimeBonus = 0,
        MayhemCharge = 1
    }

    /// <summary>
    /// 佣兵模式场内时间奖励球（绿色水晶）与狂攻充能球（金色水晶）：
    /// 支持 F 键近距互动、近身自动拾取、以及武器射击击碎（IMercenaryShootableOrb）。
    /// 不声明 Update，全部动画与距离检测由 MercenaryModeController 集中驱动。
    /// </summary>
    public sealed class MercenaryBonusOrb : MonoBehaviour, IMercenaryShootableOrb
    {
        internal const float HoverHeight = 1.15f;
        private const float MaxGroundHeightDifference = 1.5f;
        private static Mesh sharedCrystalMesh;
        private static Texture2D sharedSoftDustTexture;

        private readonly System.Collections.Generic.List<Material> runtimeMaterials = new System.Collections.Generic.List<Material>();
        private MercenaryOrbKind orbKind;
        private float bonusValue;
        private bool consumed;
        private Vector3 basePosition;
        private Transform visualSpinTransform;
        private Transform outerCrystalTransform;
        private Transform innerCoreTransform;
        private Action<MercenaryBonusOrb> onCollected;

        public MercenaryOrbKind OrbKind
        {
            get
            {
                return orbKind;
            }
        }

        public float BonusValue
        {
            get
            {
                return bonusValue;
            }
        }

        public bool IsConsumed
        {
            get
            {
                return consumed;
            }
        }

        public Vector3 PromptWorldPosition
        {
            get
            {
                return transform.position + new Vector3(0f, 0.35f, 0f);
            }
        }

        public static MercenaryBonusOrb Spawn(
            Vector3 worldPosition,
            MercenaryOrbKind kind,
            float value,
            Action<MercenaryBonusOrb> collectedCallback)
        {
            GameObject root = new GameObject("MercenaryOrb_" + kind);
            root.transform.position = worldPosition;

            SphereCollider hitCollider = root.AddComponent<SphereCollider>();
            hitCollider.radius = 0.56f;
            hitCollider.isTrigger = true;

            MercenaryBonusOrb orb = root.AddComponent<MercenaryBonusOrb>();
            orb.InitializeInternal(kind, worldPosition, value, collectedCallback);
            return orb;
        }

        private void InitializeInternal(
            MercenaryOrbKind kind,
            Vector3 anchorPosition,
            float value,
            Action<MercenaryBonusOrb> collectedCallback)
        {
            orbKind = kind;
            basePosition = anchorPosition;
            bonusValue = value;
            consumed = false;
            onCollected = collectedCallback;

            Color primaryColor;
            Color coreColor;
            string prefabResourcePath;
            if (kind == MercenaryOrbKind.TimeBonus)
            {
                primaryColor = new Color(0.16f, 0.92f, 0.36f, 0.86f);
                coreColor = new Color(0.62f, 1f, 0.72f, 1f);
                prefabResourcePath = "MercenariesUI/Orbs/MercenaryTimeOrb";
            }
            else
            {
                primaryColor = new Color(1f, 0.76f, 0.14f, 0.88f);
                coreColor = new Color(1f, 0.96f, 0.62f, 1f);
                prefabResourcePath = "MercenariesUI/Orbs/MercenaryMayhemOrb";
            }

            GameObject orbPrefab = Resources.Load<GameObject>(prefabResourcePath);
            if (orbPrefab != null)
            {
                GameObject instance = UnityEngine.Object.Instantiate(orbPrefab, transform, false);
                instance.name = "OriginalOrbVisual";
                visualSpinTransform = instance.transform;
            }
            else
            {
                Mesh crystalMesh = GetOrCreateCrystalMesh();

                GameObject outerObj = new GameObject("OuterCrystal");
                outerObj.transform.SetParent(transform, false);
                outerObj.transform.localScale = new Vector3(0.46f, 0.64f, 0.46f);
                MeshFilter outerFilter = outerObj.AddComponent<MeshFilter>();
                outerFilter.sharedMesh = crystalMesh;
                MeshRenderer outerRenderer = outerObj.AddComponent<MeshRenderer>();
                Material outerMat = CreateCrystalMaterial(primaryColor, 1.55f, true);
                runtimeMaterials.Add(outerMat);
                outerRenderer.sharedMaterial = outerMat;
                outerCrystalTransform = outerObj.transform;

                GameObject innerObj = new GameObject("InnerCore");
                innerObj.transform.SetParent(transform, false);
                innerObj.transform.localScale = new Vector3(0.24f, 0.36f, 0.24f);
                MeshFilter innerFilter = innerObj.AddComponent<MeshFilter>();
                innerFilter.sharedMesh = crystalMesh;
                MeshRenderer innerRenderer = innerObj.AddComponent<MeshRenderer>();
                Material innerMat = CreateCrystalMaterial(coreColor, 2.85f, false);
                runtimeMaterials.Add(innerMat);
                innerRenderer.sharedMaterial = innerMat;
                innerCoreTransform = innerObj.transform;
            }

            GameObject haloObj = new GameObject("OrbPointLight");
            haloObj.transform.SetParent(transform, false);
            Light pointLight = haloObj.AddComponent<Light>();
            pointLight.type = LightType.Point;
            pointLight.color = coreColor;
            pointLight.range = 1.9f;
            pointLight.intensity = 0.85f;
            pointLight.shadows = LightShadows.None;

            BuildAmbientDustParticles(coreColor, primaryColor);
        }

        public void TickVisualAndProximity(
            float timeSeconds,
            float deltaTime,
            Vector3 playerPosition,
            float proximityRadius,
            float interactRadius,
            bool interactKeyPressed,
            out bool isWithinInteractRange)
        {
            isWithinInteractRange = false;
            if (consumed)
            {
                return;
            }

            float hoverOffset = Mathf.Sin(timeSeconds * 2.8f + basePosition.x * 0.7f) * 0.16f;
            transform.position = new Vector3(basePosition.x, basePosition.y + hoverOffset, basePosition.z);

            if (visualSpinTransform != null)
            {
                visualSpinTransform.Rotate(0f, 52f * deltaTime, 0f, Space.Self);
            }

            if (outerCrystalTransform != null)
            {
                outerCrystalTransform.Rotate(14f * deltaTime, 68f * deltaTime, 0f, Space.Self);
            }

            if (innerCoreTransform != null)
            {
                innerCoreTransform.Rotate(-22f * deltaTime, -92f * deltaTime, 0f, Space.Self);
                float pulse = 1f + Mathf.Sin(timeSeconds * 5.2f) * 0.12f;
                innerCoreTransform.localScale = new Vector3(0.24f * pulse, 0.36f * pulse, 0.24f * pulse);
            }

            // 用固定悬浮基准判断楼层，避免上下浮动改变拾取提示。
            float groundHeight = basePosition.y - HoverHeight;
            if (Mathf.Abs(groundHeight - playerPosition.y) > MaxGroundHeightDifference)
            {
                return;
            }

            Vector3 delta = basePosition - playerPosition;
            delta.y = 0f;
            float sqrHorizDist = delta.sqrMagnitude;

            if (sqrHorizDist <= interactRadius * interactRadius)
            {
                isWithinInteractRange = true;
                if (interactKeyPressed)
                {
                    TriggerCollect();
                }
            }
        }

        public void TriggerOrbShatterFromShot()
        {
            if (consumed)
            {
                return;
            }

            TriggerCollect();
        }

        public void TriggerCollect()
        {
            if (consumed)
            {
                return;
            }

            consumed = true;
            SpawnShatterParticles();

            Action<MercenaryBonusOrb> callback = onCollected;
            if (callback != null)
            {
                callback.Invoke(this);
            }

            gameObject.SetActive(false);
        }

        private void SpawnShatterParticles()
        {
            GameObject vfxObj = new GameObject("OrbShatterVfx_" + orbKind);
            vfxObj.transform.position = transform.position;

            ParticleSystem ps = vfxObj.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.65f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.62f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3.4f, 7.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.20f);
            main.gravityModifier = 0.9f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            if (orbKind == MercenaryOrbKind.TimeBonus)
            {
                main.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(0.24f, 1f, 0.48f, 1f),
                    new Color(0.75f, 1f, 0.82f, 1f));
            }
            else
            {
                main.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(1f, 0.78f, 0.14f, 1f),
                    new Color(1f, 0.96f, 0.58f, 1f));
            }

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new ParticleSystem.Burst[]
            {
                new ParticleSystem.Burst(0f, 30)
            });

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.22f;

            ParticleSystemRenderer renderer = vfxObj.GetComponent<ParticleSystemRenderer>();
            Shader shader = Shader.Find("Legacy Shaders/Particles/Additive");
            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            if (renderer != null && shader != null)
            {
                Material mat = new Material(shader);
                Texture2D dustTex = Resources.Load<Texture2D>("MercenariesUI/Vfx/tex_capcom_dust_single_0003_alpg");
                if (dustTex != null)
                {
                    mat.mainTexture = dustTex;
                    ParticleSystem.TextureSheetAnimationModule sheet = ps.textureSheetAnimation;
                    sheet.enabled = true;
                    sheet.mode = ParticleSystemAnimationMode.Grid;
                    sheet.numTilesX = 4;
                    sheet.numTilesY = 1;
                    sheet.animation = ParticleSystemAnimationType.WholeSheet;
                    sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
                    sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.99f);
                }
                else
                {
                    dustTex = Resources.Load<Texture2D>("MercenariesUI/Textures/mc_ui2720_iam");
                    if (dustTex != null)
                    {
                        mat.mainTexture = dustTex;
                    }
                    else
                    {
                        mat.mainTexture = GetOrCreateSoftDustTexture();
                    }
                }

                if (orbKind == MercenaryOrbKind.TimeBonus)
                {
                    mat.color = new Color(0.42f, 1f, 0.58f, 1f);
                }
                else
                {
                    mat.color = new Color(1f, 0.86f, 0.30f, 1f);
                }

                runtimeMaterials.Add(mat);
                renderer.sharedMaterial = mat;
            }

            // 增加中心扩散光环与星芒闪烁，贴合原作击碎瞬间爆发。
            Texture2D burstIcon = Resources.Load<Texture2D>("MercenariesUI/Vfx/tex_capcom_light_ring_0000_alpg");
            if (burstIcon == null)
            {
                burstIcon = Resources.Load<Texture2D>("MercenariesUI/Textures/mc_ui2720_iam");
            }

            if (burstIcon != null && shader != null)
            {
                GameObject flashObj = new GameObject("OrbStarburstFlash");
                flashObj.transform.SetParent(vfxObj.transform, false);
                ParticleSystem flashPs = flashObj.AddComponent<ParticleSystem>();
                flashPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ParticleSystem.MainModule flashMain = flashPs.main;
                flashMain.playOnAwake = false;
                flashMain.loop = false;
                flashMain.duration = 0.28f;
                flashMain.startLifetime = 0.24f;
                flashMain.startSpeed = 0f;
                flashMain.startSize = 1.25f;
                if (orbKind == MercenaryOrbKind.TimeBonus)
                {
                    flashMain.startColor = new Color(0.55f, 1f, 0.68f, 0.95f);
                }
                else
                {
                    flashMain.startColor = new Color(1f, 0.92f, 0.45f, 0.95f);
                }

                ParticleSystem.EmissionModule flashEmission = flashPs.emission;
                flashEmission.rateOverTime = 0f;
                flashEmission.SetBursts(new ParticleSystem.Burst[]
                {
                    new ParticleSystem.Burst(0f, 1)
                });

                ParticleSystem.SizeOverLifetimeModule sizeOverLife = flashPs.sizeOverLifetime;
                sizeOverLife.enabled = true;
                AnimationCurve burstCurve = new AnimationCurve(
                    new Keyframe(0f, 0.35f),
                    new Keyframe(0.35f, 1.15f),
                    new Keyframe(1f, 0.05f));
                sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, burstCurve);

                ParticleSystemRenderer flashRenderer = flashObj.GetComponent<ParticleSystemRenderer>();
                Material flashMat = new Material(shader);
                flashMat.mainTexture = burstIcon;
                runtimeMaterials.Add(flashMat);
                flashRenderer.sharedMaterial = flashMat;
                flashPs.Play();
            }

            SpawnCrystalShardMeshParticles(vfxObj.transform);

            ps.Play();
            Destroy(vfxObj, 1.35f);
        }

        private void SpawnCrystalShardMeshParticles(Transform parent)
        {
            string fbxPath;
            string baseTexPath;
            Color shardTint;
            if (orbKind == MercenaryOrbKind.TimeBonus)
            {
                fbxPath = "MercenariesUI/Orbs/mesh_0015_gm84_400_00_0000";
                baseTexPath = "MercenariesUI/Vfx/_bonusobjects_base_00";
                shardTint = new Color(0.38f, 1f, 0.56f, 1f);
            }
            else
            {
                fbxPath = "MercenariesUI/Orbs/mesh_0015_gm84_401_00_0000";
                baseTexPath = "MercenariesUI/Vfx/_bonusobjects_base_01";
                shardTint = new Color(1f, 0.85f, 0.28f, 1f);
            }

            GameObject shatterPrefab = Resources.Load<GameObject>(fbxPath);
            if (shatterPrefab == null)
            {
                return;
            }

            MeshFilter[] filters = shatterPrefab.GetComponentsInChildren<MeshFilter>(true);
            float refMaxDim = 0f;
            for (int index = 0; index < filters.Length; index++)
            {
                if (filters[index] == null || filters[index].sharedMesh == null || filters[index].sharedMesh.vertexCount <= 0)
                {
                    continue;
                }

                Vector3 sz = filters[index].sharedMesh.bounds.size;
                float dim = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
                if (dim > refMaxDim)
                {
                    refMaxDim = dim;
                }
            }

            if (refMaxDim <= 0.0001f)
            {
                return;
            }

            System.Collections.Generic.List<Mesh> validMeshes = new System.Collections.Generic.List<Mesh>(4);
            for (int index = 0; index < filters.Length; index++)
            {
                if (filters[index] == null || filters[index].sharedMesh == null || filters[index].sharedMesh.vertexCount <= 0)
                {
                    continue;
                }

                Vector3 sz = filters[index].sharedMesh.bounds.size;
                float dim = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
                if (dim < refMaxDim * 0.25f)
                {
                    continue;
                }

                validMeshes.Add(filters[index].sharedMesh);
                if (validMeshes.Count >= 4)
                {
                    break;
                }
            }

            if (validMeshes.Count == 0)
            {
                return;
            }

            float minScale = Mathf.Clamp(0.14f / refMaxDim, 0.15f, 80f);
            float maxScale = Mathf.Clamp(0.26f / refMaxDim, minScale + 0.05f, 80f);

            GameObject shardObj = new GameObject("OrbCrystalShards");
            shardObj.transform.SetParent(parent, false);
            ParticleSystem shardPs = shardObj.AddComponent<ParticleSystem>();
            shardPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = shardPs.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.85f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.80f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.8f, 6.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(minScale, maxScale);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 1.65f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startColor = shardTint;

            ParticleSystem.EmissionModule emission = shardPs.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new ParticleSystem.Burst[]
            {
                new ParticleSystem.Burst(0f, 14)
            });

            ParticleSystem.ShapeModule shape = shardPs.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.18f;

            ParticleSystem.RotationOverLifetimeModule rotOverLife = shardPs.rotationOverLifetime;
            rotOverLife.enabled = true;
            rotOverLife.x = new ParticleSystem.MinMaxCurve(-5f, 5f);
            rotOverLife.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rotOverLife.z = new ParticleSystem.MinMaxCurve(-5f, 5f);

            ParticleSystem.SizeOverLifetimeModule sizeOverLife = shardPs.sizeOverLifetime;
            sizeOverLife.enabled = true;
            AnimationCurve shrinkCurve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.65f, 0.85f),
                new Keyframe(1f, 0.05f));
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, shrinkCurve);

            ParticleSystemRenderer renderer = shardObj.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.renderMode = ParticleSystemRenderMode.Mesh;
                renderer.SetMeshes(validMeshes.ToArray());

                Shader shardShader = Shader.Find("Standard");
                if (shardShader == null)
                {
                    shardShader = Shader.Find("Sprites/Default");
                }

                if (shardShader != null)
                {
                    Material shardMat = new Material(shardShader);
                    Texture2D baseTex = Resources.Load<Texture2D>(baseTexPath);
                    if (baseTex != null)
                    {
                        shardMat.mainTexture = baseTex;
                    }

                    shardMat.color = shardTint;
                    if (shardMat.HasProperty("_Metallic"))
                    {
                        shardMat.SetFloat("_Metallic", 0.15f);
                    }

                    if (shardMat.HasProperty("_Glossiness"))
                    {
                        shardMat.SetFloat("_Glossiness", 0.78f);
                    }

                    if (shardMat.HasProperty("_EmissionColor"))
                    {
                        shardMat.EnableKeyword("_EMISSION");
                        shardMat.SetColor("_EmissionColor", shardTint * 0.65f);
                    }

                    runtimeMaterials.Add(shardMat);
                    renderer.sharedMaterial = shardMat;
                }
            }

            shardPs.Play();
        }

        private void BuildAmbientDustParticles(Color coreColor, Color primaryColor)
        {
            GameObject dustObj = new GameObject("OrbAmbientDust");
            dustObj.transform.SetParent(transform, false);
            ParticleSystem dustPs = dustObj.AddComponent<ParticleSystem>();
            dustPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = dustPs.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.35f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
            main.gravityModifier = -0.14f;
            main.maxParticles = 32;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(coreColor.r, coreColor.g, coreColor.b, 0.85f),
                new Color(primaryColor.r, primaryColor.g, primaryColor.b, 0.55f));

            ParticleSystem.EmissionModule emission = dustPs.emission;
            emission.rateOverTime = 14f;

            ParticleSystem.ShapeModule shape = dustPs.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.42f;

            ParticleSystem.ColorOverLifetimeModule colOver = dustPs.colorOverLifetime;
            colOver.enabled = true;
            Gradient gradient = new Gradient();
            gradient.SetKeys(
                new GradientColorKey[]
                {
                    new GradientColorKey(coreColor, 0f),
                    new GradientColorKey(primaryColor, 1f)
                },
                new GradientAlphaKey[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.9f, 0.25f),
                    new GradientAlphaKey(0f, 1f)
                });
            colOver.color = gradient;

            Shader shader = Shader.Find("Legacy Shaders/Particles/Additive");
            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            ParticleSystemRenderer renderer = dustObj.GetComponent<ParticleSystemRenderer>();
            if (renderer != null && shader != null)
            {
                Texture2D auraTex = Resources.Load<Texture2D>("MercenariesUI/Vfx/tex_capcom_dust_single_0003_alpg");
                if (auraTex != null)
                {
                    ParticleSystem.TextureSheetAnimationModule sheet = dustPs.textureSheetAnimation;
                    sheet.enabled = true;
                    sheet.mode = ParticleSystemAnimationMode.Grid;
                    sheet.numTilesX = 4;
                    sheet.numTilesY = 1;
                    sheet.animation = ParticleSystemAnimationType.WholeSheet;
                    sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
                    sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.99f);
                }
                else
                {
                    auraTex = Resources.Load<Texture2D>("MercenariesUI/Vfx/_bonusobjects_aura_00");
                    if (auraTex == null)
                    {
                        auraTex = GetOrCreateSoftDustTexture();
                    }
                }

                Material dustMat = new Material(shader);
                dustMat.mainTexture = auraTex;
                runtimeMaterials.Add(dustMat);
                renderer.sharedMaterial = dustMat;
            }

            dustPs.Play();
        }

        private static Texture2D GetOrCreateSoftDustTexture()
        {
            if (sharedSoftDustTexture != null)
            {
                return sharedSoftDustTexture;
            }

            const int size = 32;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            Color32[] pixels = new Color32[size * size];
            float center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - center) / center;
                    float dy = (y - center) / center;
                    float falloff = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    byte val = (byte)Mathf.RoundToInt(Mathf.Pow(falloff, 2.2f) * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, val);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            sharedSoftDustTexture = tex;
            return sharedSoftDustTexture;
        }

        private void OnDestroy()
        {
            for (int index = 0; index < runtimeMaterials.Count; index++)
            {
                Material mat = runtimeMaterials[index];
                if (mat != null)
                {
                    Destroy(mat);
                }
            }

            runtimeMaterials.Clear();
        }

        private static Material CreateCrystalMaterial(Color tint, float emissionBoost, bool transparent)
        {
            Shader shader = Shader.Find("Standard");
            Material mat = new Material(shader);
            mat.color = tint;
            if (transparent)
            {
                mat.SetFloat("_Mode", 3f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.EnableKeyword("_ALPHABLEND_ON");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = 3000;
            }

            mat.SetFloat("_Metallic", 0.25f);
            mat.SetFloat("_Glossiness", 0.92f);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", new Color(tint.r, tint.g, tint.b, 1f) * emissionBoost);
            return mat;
        }

        private static Mesh GetOrCreateCrystalMesh()
        {
            if (sharedCrystalMesh != null)
            {
                return sharedCrystalMesh;
            }

            Vector3 top = new Vector3(0f, 0.72f, 0f);
            Vector3 bottom = new Vector3(0f, -0.72f, 0f);
            Vector3 p0 = new Vector3(0.55f, 0f, 0f);
            Vector3 p1 = new Vector3(0f, 0f, 0.55f);
            Vector3 p2 = new Vector3(-0.55f, 0f, 0f);
            Vector3 p3 = new Vector3(0f, 0f, -0.55f);

            Vector3[] verts = new Vector3[]
            {
                top, p1, p0,
                top, p2, p1,
                top, p3, p2,
                top, p0, p3,
                bottom, p0, p1,
                bottom, p1, p2,
                bottom, p2, p3,
                bottom, p3, p0
            };

            int[] tris = new int[verts.Length];
            for (int index = 0; index < tris.Length; index++)
            {
                tris[index] = index;
            }

            Mesh mesh = new Mesh();
            mesh.name = "MercenaryCrystalOctahedron";
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            sharedCrystalMesh = mesh;
            return sharedCrystalMesh;
        }
    }
}
