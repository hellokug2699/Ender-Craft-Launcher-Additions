# Ender Craft Launcher Additions（官方扩展仓库）

本仓库是 **Ender Craft Launcher (ECL)** 官方可选扩展（Additions）的**独立源码、打包、签名目录与 Release 分发仓库**。主启动器仓库 [`hellokug2699/Ender-Craft-Launcher`](https://github.com/hellokug2699/Ender-Craft-Launcher) 与本仓库彻底解耦：玩家在 ECL 应用内的「设置 → 扩展管理」中即可直接浏览、获取、更新、回滚与卸载所有官方扩展。

---

## 仓库目录结构

- `additions/` — 全部 **25 个官方扩展**源码与结构化数据包（22 个功能扩展 + 3 个独立数据包扩展）
- `tests/ECL.Additions.Tests/` — 全部官方扩展的隔离宿主与端到端集成测试套件（含多 JDK Audio Bridge Agent 实测）
- `ECL.Additions.sln` — 全部功能扩展与测试套件的独立 .NET 10 解决方案
- `catalog.json` — ECL 客户端读取的官方扩展总目录
- `catalog.json.sig` — `catalog.json` 的独立 RSA-PSS-SHA256 签名信封
- `trust/additions-trust.json` — 与主仓库 `build/additions-trust.json` 一致的官方公钥信任锚点
- `scripts/pack-additions.ps1` — 确定性构建并打包全部 25 个官方扩展（生成 `.zip` 与 `addition.json` 文件清单）
- `scripts/publish-addition.ps1` — 上传扩展资产至本仓库 GitHub Releases、更新 `catalog.json` 并生成 RSA-PSS-SHA256 签名
- `scripts/build-audio-bridge-agents.ps1` — 编译多版本 Java（8 / 17 / 21 / 25 + Universal Multi-Release）Audio Bridge Agent JAR 与清单
- `.github/workflows/` — 只读校验（`ci.yml` / `validate-catalog.yml`）与受控发布流水线（`publish-additions.yml`）

---

## 官方扩展清单（25 项）

### 功能扩展（Feature Additions，22 项）

| 扩展 ID | 名称 | 简介 |
| :--- | :--- | :--- |
| `ecl.vanilla-toolkit` | Vanilla Toolkit | 原版规则查询、坐标/附魔/铁砧计算与指令辅助工具 |
| `ecl.diagnostic-engine` | Minecraft Diagnostic Engine | 日志与崩溃报告解析、环境关联与本地诊断引擎 |
| `ecl.performance-monitor` | Performance Monitor | 低开销进程/系统与游戏侧 Tick 性能监控 |
| `ecl.performance-profiler` | Performance Profiler | JFR 实时性能分析与火焰图/采样热点定位 |
| `ecl.network-diagnostics` | Network Diagnostics | 服务器连接、DNS、延迟与代理网络诊断 |
| `ecl.nbt-explorer` | NBT Explorer | 只读/受控 NBT 与游戏数据文件浏览编辑 |
| `ecl.github-project-center` | GitHub Project Center | 原生 GitHub 项目协作中心（Release / Issues / Discussions） |
| `ecl.world-region-selector` | World Region Selector | 世界地图与 MCA Region / Chunk 浏览管理工具 |
| `ecl.schematic-preview` | Schematic Preview | `.litematic` / `.schem` / `.schematic` / `.nbt` 分层切片与 3D 预览 |
| `ecl.resource-pack-studio` | Resource Pack Studio | 资源包结构检视、方块状态与模型依赖分析 |
| `ecl.appearance-enhance` | Appearance Enhance | 角色外观与皮肤/披风增强预览工具 |
| `ecl.map-art-studio` | Map Art Studio | 地图画调色板量化、抖动转换与 NBT 导出 |
| `ecl.music-player` | Music Player | 本地音频与游戏内 Audio Bridge Agent (ABA) 联动播放器 |
| `ecl.media-engine` | Media Engine | 截图、录像与媒体转码处理工具 |
| `ecl.player-workspace` | Player Workspace | 玩家档案、背包与统计数据工作区 |
| `ecl.world-generation-analysis` | World Generation Analysis | 种子群系/结构预测、史莱姆区块、要塞环与数据包分析 |
| `ecl.ai-agent-runtime` | AI Agent Runtime | 有向无环计划编排、先读后写与变更集审批运行时 |
| `ecl.ai` | ECL AI | 本地知识库、受控检索与自带 API 诊断对话助手 |
| `ecl.multiplayer` | ECL Multiplayer | 私人联机会话管理与协议适配器协作工具 |
| `ecl.shader-studio` | Shader Studio | 光影包 ZIP 检视、GLSL 静态分析与多后端 3D 渲染预览 |
| `ecl.browser` | ECL Browser | 隔离内置浏览工作区（默认 Bing、多引擎与内容过滤） |
| `ecl.recipe-explorer` | ECL Recipe Explorer | JEI/EMI 风格 L3 混合配方图鉴、矿物维度指引与模块化机械 3D 蓝图预览 |

### 数据扩展（Data Additions，3 项）

| 扩展 ID | 名称 | 简介 |
| :--- | :--- | :--- |
| `ecl.vanilla-toolkit-data` | Vanilla Toolkit Data | Minecraft 原版版本化结构化注册表数据包 |
| `ecl.diagnostic-knowledge-base` | Diagnostic Knowledge Base | 可独立更新的 Minecraft 诊断规则与故障解决方案知识库 |
| `ecl.publisher-trust-database` | Publisher Trust Database | 只读发布者来源与信任状态参考数据库 |

---

## 下载通道与签名校验规范

- **官方签名目录地址（ECL 内置默认源）**：
  - 目录：`https://raw.githubusercontent.com/hellokug2699/Ender-Craft-Launcher-Additions/main/catalog.json`
  - 签名：`https://raw.githubusercontent.com/hellokug2699/Ender-Craft-Launcher-Additions/main/catalog.json.sig`
- **Release 资产命名规范**：
  - Release 标签：`additions-<additionId>-<version>`
  - 资产文件名：`<additionId>-<version>.zip`
  - 下载链接：`https://github.com/hellokug2699/Ender-Craft-Launcher-Additions/releases/download/additions-<additionId>-<version>/<additionId>-<version>.zip`
- **安全校验链**：
  1. ECL 使用内置公钥 `additions-trust.json` 校验 `catalog.json.sig`（RSA-PSS-SHA256）；
  2. 下载扩展包后校验压缩包整体 SHA-256 与字节长度；
  3. 解压到隔离 staging 目录并逐文件核对 `addition.json` 清单哈希，全部通过后才原子切换至版本目录。

---

## 本地构建与打包

确保同级目录存在主仓库 `../Ender-Craft-Launcher`（或通过 `-p:EclRepoRoot=<路径>` 指定）：

```powershell
# 1. 构建全部 22 个功能扩展与测试套件
dotnet build ECL.Additions.sln -c Release

# 2. 运行全部官方扩展端到端隔离测试
dotnet test tests/ECL.Additions.Tests/ECL.Additions.Tests.csproj -c Release --no-build

# 3. 打包全部 25 个官方扩展（输出至 artifacts/addition-packages）
pwsh -NoProfile -File scripts/pack-additions.ps1
```

## 开源许可

本仓库所有源代码与数据文件均遵循 [GNU General Public License v3.0 only (GPL-3.0-only)](LICENSE)。
