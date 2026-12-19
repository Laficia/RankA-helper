# LuckyStarMOGAI

基于 [NiGuangOwO/LuckyStar](https://github.com/NiGuangOwO/LuckyStar) 定制的《最终幻想 XIV》国服（API 15）农怪与 B 怪巡航插件。

## 主要功能

- **S 怪触发农怪**：保留原版六个农怪项目（颇胝迦、沉思之物、伊休妲、优昙婆罗花、卢克洛塔、蚓螈巨虫），并新增**红玉海巨大鳐三洞循环**（采贝洞 → 石牡丹岩窟 → 镜仙洞，支持骑乘飞行/潜水、分类计数达标跳过与死亡自动返回）。
- **进闸查询与一键前往**：查看上述 7 只农怪 S 怪的四大区开闸进度，支持一键跨服并传送至对应地图（优先调用 DR 快捷跨服，未启用时回退 Lifestream）。
- **B 级狩猎巡航**：自动规划野外地图 B 怪路线，可按种类设置目标击杀数，达标或发现活 S 怪自动提醒/停机。
- **自动适配寻路与循环**：寻路自动优先使用 Navex，未安装时回退国服 vnavmesh；自动循环支持 AE、RotationSolverReborn、Wrath Combo 和 PromeRotation。

## 安装与命令

在国服卫月「设置 → 第三方插件库」添加统一主订阅库：

```text
https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json
```

刷新后搜索 **LuckyStarMOGAI** 安装（使用前请先停用原版 LuckyStar 避免命令冲突）。

| 命令 | 说明 |
| --- | --- |
| `/luckystar` | 打开或关闭主窗口 |
| `/luckystar start` | 开始上次选择的农怪项目 |
| `/luckystar b [次数]` | 启动当前地图 B 级狩猎巡航 |
| `/luckystar hud` | 开关迷你悬浮状态条 |
| `/luckystar nav` | 查看当前生效的寻路引擎状态 |
| `/luckystar stop` | 停止当前农怪、巡航或跨服任务 |

## 本地编译

```powershell
dotnet build src/LuckyStar.csproj -c Release
dotnet run --project tests/Regression.csproj -c Release
```

## 许可与署名

- 原作者：NiGuangOwO（基于上游 `51c2a355` / v1.2.0.0），国服定制维护：Laficia。
- 本项目按 **AGPL-3.0-or-later** 发布，详见 [LICENSE.md](LICENSE.md) 与 [NOTICE.md](NOTICE.md)。
- 第三方许可见 [THIRD-PARTY-LICENSES](THIRD-PARTY-LICENSES/)。
