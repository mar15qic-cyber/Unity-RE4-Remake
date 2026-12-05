# 《生化危机4 重制版》第一章村庄战斗 Unity 复刻项目（源码与核心配置）

基于 **Unity 6 (`6000.0.76f1`)** 与内置渲染管线（Built-in Render Pipeline）实现的第三人称动作射击项目，复刻《生化危机4 重制版》第一章村庄遭遇战完整玩法闭环（标题进入 → 潜行巡逻 → 发现交战 → 波次增援 → 鸣钟退场 → 胜败结算）。

本仓库收录项目**全部运行时 C# 源码、程序集架构定义（`.asmdef`）、输入动作资产、正式场景与核心配置**（已剔除自动化测试脚本、编辑器辅助工具与本机私有开发包依赖）。

---

## 核心系统与技术亮点

- **角色 3C 与八方向 Locomotion**：基于 `Rigidbody` 实现八方向移动、瞄准、冲刺、蹲伏及受伤反馈，统一动画驱动器调度 `Animator` 参数，并结合 `FinalIK (LimbIK)` 按武器阶段平滑过渡双臂握持权重；基于 `Cinemachine 3` 实现越肩/瞄准镜头切换、三自由度防穿墙避障求解及统一 `AimResolver` 瞄准解算。
- **双通道动作事务与战斗系统**：拆分玩家武器通道与全身动作通道，以事务编号（`transactionId`）与状态切入序号校验动画回调与中断恢复，防止换弹、切枪、受击被打断后出现状态残留；武器弹匣与背包备弹解耦，支持多枪械射线/散弹判定、骨骼 `Hitbox` 分部位倍率结算、硬直体术与小刀招架/处决闭环。
- **敌人多模态感知与 AI 行为树**：融合视觉（扇区/遮挡射线、区分站蹲视距、警觉度连续累积与衰减）、听觉（脚步声调查与枪声事件广播）与受击感知，解耦“个体发现”与“群体集结”以兼顾潜行暗杀；以 `Behavior Designer` 组织死亡、受击、爬行起身、巡逻、调查、追击与攻击决策，将执行下沉至控制层，并结合 `A* Pathfinding`、敌群并发攻击名额审批与包抄站位避免扎堆出招。
- **双角色 QTE 配对交互**：实现正面/背面抓取、潜行暗杀、电锯格挡及倒地补刀等双人交互流程，通过会话状态与统一源帧时钟同步双方动画、根轨位移、接触结算、`ActionMap` 切换与专用镜头，并处理狭窄空间/遮挡回退及死亡或异常中断时的状态回收。
- **网格背包、动态掉落与生命周期**：实现 RE4 风格二维网格背包与仓库寄存（旋转、堆叠、移动、合成与自动整理）及多因子动态掉落权重计算；引入句柄式多模态权限仲裁（暂停/背包/QTE 互斥合并）、MVP 准星与带租用版本号的对象池。
- **程序集分层解耦**：通过 4 个显式运行时 `.asmdef` 划分 `Game.Contracts`、`Game.CombatRules`、`Game.InventoryRules` 与 `Game.MissionRules`，其中战斗与任务规则层启用零引擎依赖（`noEngineReferences: true`）纯 C# 逻辑。

---

## 目录结构说明

```text
Assets/
├── Scripts/
│   ├── 01_Core/                 # 对局流程、启动门控、多模态权限仲裁、章节任务与波次生成
│   ├── 02_Player/               # 玩家 3C 控制、输入桥接、双通道动作事务、IK 与场景交互
│   ├── 03_Enemy/                # 敌人感知、Behavior Designer 任务、运动凭证、A* 导航与敌群战术
│   ├── 04_Combat/               # 枪械系统、骨骼命中盒与伤害结算
│   ├── 05_QTEAndCamera/         # 双角色 QTE 会话协调、Cinemachine 3 避障与瞄准解算
│   ├── 06_InventoryAndUI/       # 背包/仓库宿主、MVP 准星与游戏内 HUD/界面
│   ├── 07_AudioAndSupport/      # 音频管理、动态掉落计算与租用版本对象池
│   └── 架构/                    # 公共契约、战斗规则、背包规则、任务规则（.asmdef 分层）
├── RE4ChapterOneAnimationLoop/  # 原版动作循环运行时驱动脚本（不含大型动作资产）
├── RE4ChapterOneVillage/        # 正式村庄主场景（VillageBattleLighting.unity）与渲染/语音配置
├── Scenes/                      # 标题（TitleScreen）、背包（InventoryScene）、仓库（StorageBoxScene）
├── Configs/                     # 武器参数与第一章波次配置
├── Settings/                    # 武器镜头、输入及质量配置
├── AI/                          # Behavior Designer 行为树资产
├── Prefab/                      # 角色、敌人与交互核心预制件骨架
└── Navigation/                  # 村庄 A* 导航图缓存
```

---

## 环境要求与运行说明

- **Unity 版本**：`6000.0.76f1`（见 `ProjectSettings/ProjectVersion.txt`）
- **渲染管线**：Built-in Render Pipeline

> **关于完整资源与第三方商业插件**：  
> 由于原工程包含约 22 GB 的高精度动画/模型/音频资产（单文件最大近 1 GB，超出 GitHub 限制）以及商业第三方插件，本仓库仅托管核心 C# 源码、工程架构与轻量配置，不包含以下内容：
> 1. 第三方插件源码/资产：`Behavior Designer`、`FinalIK`、`A* Pathfinding Project`、`DOTween`；
> 2. 大体积模型、贴图、动画库、音频与独立审阅资源目录；
> 3. 工程内部 `EditMode` 自动化测试脚本与编辑器批量制作工具。
>
> 如需在 Unity 编辑器中完整打开并运行：请使用 Unity `6000.0.76f1` 打开工程，按原工程结构补齐上述插件及外部资源补丁包，然后从 `Assets/Scenes/TitleScreen.unity` 进入游戏。  
> 如仅需直接试玩体验，建议使用单独发布的 Windows 免安装可执行构建包。
