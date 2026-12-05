/// <summary>
/// 音效事件名称常量
/// 业务脚本通过这些常量引用事件名称，避免硬编码字符串
/// </summary>
public static class AudioEventNames
{
    // 武器
    public const string PistolFire = "pistol_fire";
    public const string PistolDryFire = "pistol_dry_fire";
    public const string PistolReload = "pistol_reload";
    public const string RifleFire = "rifle_fire";
    public const string RifleDryFire = "rifle_dry_fire";
    public const string RifleReload = "rifle_reload";
    public const string MeleeAttack = "melee_attack";
    public const string MeleeHit = "melee_hit";
    public const string MeleeHitNormal = "melee_hit_normal";
    public const string MeleeHitCritical = "melee_hit_critical";
    public const string MeleeHitCriticalCrack = "melee_hit_critical_crack";
    public const string MeleeHitCriticalTail = "melee_hit_critical_tail";
    public const string VillageDoorOpen = "village_door_open";
    public const string ChainsawStart = "chainsaw_start";
    public const string ChainsawIdleLoop = "chainsaw_idle_loop";
    public const string ChainsawRev = "chainsaw_rev";
    public const string ChainsawAttack = "chainsaw_attack";
    public const string ChainsawHit = "chainsaw_hit";
    public const string ChainsawStop = "chainsaw_stop";
    // 脚步
    public const string FootstepWalk = "footstep_walk";
    public const string FootstepRun = "footstep_run";
    // 敌人
    public const string ZombieAttack = "zombie_attack";
    public const string ZombieBite = "zombie_bite";
    public const string ZombieChargedAttack = "zombie_charged_attack";
    public const string ZombieHurt = "zombie_hurt";
    public const string ZombieHeadshot = "zombie_headshot";
    public const string ZombieLimbHit = "zombie_limb_hit";
    public const string ZombiePain = "zombie_pain";
    public const string ZombieDeath = "zombie_death";
    public const string ZombieChoke = "zombie_choke";
    public const string ZombieGory = "zombie_gory";
    public const string ZombieIdle = "zombie_idle";
    public const string ZombieGrunt = "zombie_grunt";
    public const string ZombieThroat = "zombie_throat";
    public const string ZombieBreathing = "zombie_breathing";
    public const string ZombieDetection = "zombie_detection";
    public const string ZombieScream = "zombie_scream";
    public const string ZombieLocomotion = "zombie_locomotion";
    public const string ZombieGround = "zombie_ground";
    // 受击
    public const string HitBody = "hit_body";
    public const string HitHead = "hit_head";
    public const string HitLimb = "hit_limb";
    public const string PlayerHit = "player_hit";
    public const string PlayerHitLight = "player_hit_light";
    public const string PlayerHitHeavy = "player_hit_heavy";
    public const string PlayerDeath = "player_death";
    public const string PlayerBreathing = "player_breathing";
    public const string PlayerRunBreathing = "player_run_breathing";
    public const string PlayerWeaponSwitch = "player_weapon_switch";
    // 界面
    public const string UIHover = "ui_hover";
    public const string UIConfirm = "ui_confirm";
    public const string UICancel = "ui_cancel";

    public const string UITitleStart = "ui_title_start";
    public const string UITitleHover = "ui_title_hover";
    public const string UITitleConfirm = "ui_title_confirm";
    public const string UIQuitConfirm = "ui_quit_confirm";
    public const string UIOpen = "ui_open";
    public const string UIClose = "ui_close";
    public const string UIPage = "ui_page";
    public const string UIError = "ui_error";

    public const string UISettingsOpen = "ui_settings_open";
    public const string UISettingsHover = "ui_settings_hover";
    public const string UISettingsAdjust = "ui_settings_adjust";
    public const string UISettingsConfirm = "ui_settings_confirm";
    public const string UISettingsCancel = "ui_settings_cancel";
    public const string UISettingsError = "ui_settings_error";
    public const string UISettingsTab = "ui_settings_tab";

    public const string UICaseOpen = "ui_case_open";
    public const string UICaseClose = "ui_case_close";
    public const string UICaseHover = "ui_case_hover";
    public const string UICaseConfirm = "ui_case_confirm";
    public const string UICaseCancel = "ui_case_cancel";
    public const string UICaseError = "ui_case_error";
    public const string UICaseManipulate = "ui_case_manipulate";
    public const string UICaseCraft = "ui_case_craft";
    // 拾取与使用
    public const string ItemPickup = "item_pickup";
    public const string ItemUse = "item_use";
    public const string ItemPickupAmmo = "item_pickup_ammo";
    public const string ItemPickupHealing = "item_pickup_healing";
    public const string ItemPickupMaterial = "item_pickup_material";
    public const string ItemPickupKey = "item_pickup_key";
    public const string ItemPickupW870 = "item_pickup_w870";
    public const string ItemHeal = "item_heal";
    // 寄存箱
    public const string StorageBoxOpen = "box_open";
    public const string StorageBoxClose = "box_close";
}
