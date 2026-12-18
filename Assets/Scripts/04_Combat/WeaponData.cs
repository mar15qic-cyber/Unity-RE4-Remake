using UnityEngine;

/// <summary>武器瞄准镜头风格：常规越肩、无镜机瞄 ADS、装备瞄具开镜 ADS。</summary>
public enum WeaponAimStyle
{
    OverShoulder = 0,
    IronSightAds = 1,
    ScopeAds = 2
}

/// <summary>武器开火模式（半自动、全自动、单发）。</summary>
public enum FireMode
{
    Single,
    Burst,
    Auto,
    Pellet
}

/// <summary>武器、命中与战斗使用的共享配置资产 WeaponData；通过序列化引用交给宿主读取，不在此说明中推断实例状态归属。</summary>
[CreateAssetMenu(fileName = "Weapon", menuName = "RE4/Weapon Data")]
public class WeaponData : ScriptableObject
{
    public WeaponType weaponType;
    public string weaponName;
    [Header("Damage")]
    public float baseDamage = 15f;
    public float headshotMultiplier = 1.5f;
    public float bodyMultiplier = 1.0f;
    public float limbMultiplier = 0.7f;

    [Range(0f, 1f)]
    [Tooltip("单发手枪命中村民头部时的暴击概率，0 表示关闭。")]
    public float headCriticalChance;
    [Min(1f)]
    [Tooltip("手枪头部暴击在原有部位倍率之外追加的伤害倍率。")]
    public float headCriticalDamageMultiplier = 1f;
    [Range(0f, 1f)]
    [Tooltip("单发手枪命中村民手臂时的暴击概率，左右臂共用，0 表示关闭。")]
    public float armCriticalChance;
    [Min(1f)]
    [Tooltip("手枪手臂暴击在原有部位倍率之外追加的伤害倍率。")]
    public float armCriticalDamageMultiplier = 1f;
    [Header("Fire Rate")]
    public float fireRate = 0.4f;
    public int magazineSize = 12;
    public float reloadTime = 2.17f;
    /// <summary>开火模式。射击弹道模式：Single=单发精准, Pellet=散弹散射。</summary>
    [Header("Fire Mode")]
    [Tooltip("射击弹道模式：Single=单发精准, Pellet=散弹散射")]
    public FireMode fireMode = FireMode.Single;
    [Header("Range")]
    [Tooltip("射线检测最大距离")]
    public float range = 100f;
    [Header("Spread")]
    public float baseSpread = 0.02f;
    public float maxSpread = 0.08f;
    public float spreadRecovery = 2f;
    [Header("Recoil")]
    public float recoilAmount = 2f;
    public float recoilRecovery = 5f;
    /// <summary>该武器使用的摄像机配置。</summary>
    [Header("Camera")]
    [Tooltip("该武器使用的摄像机配置")]
    public CameraProfile cameraProfile;
    [Header("Ammo Reserve")]
    [Tooltip("初始备弹数量")]
    public int reserveAmmo = 0;
    [Header("Pellet (Pellet 模式专用)")]
    public int pelletCount = 6;
    public float pelletSpreadAngle = 5f;
    [Header("Audio & VFX (预留)")]
    [Min(0f)]
    public float gunshotHearingRadius = 18f;
    public AudioClip fireSound;
    public AudioClip reloadSound;
    public GameObject muzzleFlash;
    public GameObject impactEffect;
    [Header("Crosshair")]
    [Tooltip("该武器的准心配置资产")]
    public CrosshairConfig crosshairConfig;
    /// <summary>当前武器在战斗界面中显示的图标，可直接从图集子图片拖入。</summary>
    [Header("界面显示")]
    [Tooltip("当前武器在战斗界面中显示的图标，可直接从图集子图片拖入。")]
    public Sprite hudIcon;

    [Header("背枪挂点")]
    [Tooltip("拔枪交接帧中枪体根骨相对于上脊柱的位姿，由配套角色与枪体动作读取。")]
    public Pose stowedRootInSpine;

    [Header("ADS 瞄准与配件扩展")]
    [Tooltip("默认瞄准镜头模式：手枪/霰弹走越肩，春田与 CQBR 支持机瞄/开镜 ADS。")]
    public WeaponAimStyle defaultAimStyle = WeaponAimStyle.OverShoulder;

    [Tooltip("是否为栓动拉栓枪械（例如春田步枪 SR M1903）。")]
    public bool isBoltAction;

    [Tooltip("无瞄具机瞄 ADS 目标视野 FOV。")]
    [Range(15f, 65f)]
    public float ironSightAdsFov = 42f;

    [Tooltip("装备瞄准镜开镜 ADS 目标视野 FOV。")]
    [Range(8f, 45f)]
    public float scopeAdsFov = 20f;

    [Tooltip("瞄准镜开启时是否启用 Camera_RTT 实时渲染画面（对应 wp4400_00_Lens_Mat）。")]
    public bool usesScopeRenderTexture;

    [Tooltip("该武器允许挂载的配件槽位列表（例如瞄准镜、下挂激光发射器）。")]
    public GameArchitecture.WeaponAttachmentSlotKind[] supportedAttachmentSlots = System.Array.Empty<GameArchitecture.WeaponAttachmentSlotKind>();
}
