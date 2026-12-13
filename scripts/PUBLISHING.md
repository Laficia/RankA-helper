# 发布 RankA/S Helper

卫月显示名为 `RankA/S Helper`，内部名为 `RankA helper`。保留内部名以及同名的 DLL 和 JSON 文件。源码在默认分支 `source`，安装包继续通过本仓库的 GitHub Release 发布。

唯一正式订阅为 [Laficia/DalamudPlugins 主库](https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json)。旧订阅只保留迁移提示。发布时保留本仓库 `main/pluginmaster.json`、迁移包 `HuntHelperCN-migration.zip` 和已有的回退快照，详见[旧版迁移说明](../legacy/HuntHelperCN/)。

## 准备安装包

1. 本地开发和游戏测试沿用当前版本号。维护者确认推送后统一升版一次。备份上一版附件和清单，按[编译说明](../README-CN.md)构建并验证。
2. 在仓库根目录运行 `pwsh -File ./scripts/Prepare-Release.ps1 -Repository 'Laficia/RankA-helper'`。若产物位于 `HuntHelper/bin/Release/RankA helper` 或自定义目录，加上 `-PackageDirectory` 并指向同时包含 `latest.zip` 和 `RankA helper.json` 的目录。
3. 在 `obj/release-staging/v<版本号>/` 核对 `latest.zip`、`RankA helper.json`、`SHA256SUMS.txt` 和 `manifest.json`。其中 `manifest.json` 是含下载链接的单个插件对象，供主库使用。
4. 用安装包、插件 JSON 和校验文件创建对应源码提交的 GitHub Release，标签为 `v<版本号>`。也可使用以下工作流。确认附件可匿名下载且哈希一致后，再更新主库。

## 通过 GitHub Actions 发布

从最新的 `source` 创建临时分支。将新准备的 `source.zip`、`latest.zip`、`SHA256SUMS.txt` 和单对象 `manifest.json` 放在临时分支根目录。在 [Publish CN release](../.github/workflows/publish.yml) 中选择该分支。工作流会核对清单和安装包、发布源码与 Release 附件。订阅更新单独在主库完成。

## 更新主库

1. 取 `Laficia/DalamudPlugins` 最新的 `main`，将暂存的 `manifest.json` 放到 `plugins/RankA-helper/manifest.json`。
2. 在主库根目录运行 `pwsh -File ./scripts/Sync-Feeds.ps1`，检查主库清单中仅目标插件有变化，核对公开版本、下载地址、简介和安装包哈希。
3. 涉及 LuckyStarMOGAI 时，使用其[发布脚本](../LuckyStarMOGAI/scripts/Prepare-Release.ps1)产出的 `obj/release-v<版本号>/manifest.json` 更新 `plugins/LuckyStarMOGAI/manifest.json`。保留原 Release 标签格式和打包的源码与校验文件。

需要固定回退版本时，将清单放在 `source` 分支的 [rollback/](../rollback/) 目录。已有的 `main/rollback-*.json` 地址继续用于临时回退。
