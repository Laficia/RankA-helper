# 发布说明

所有插件的正式订阅与更新均统一发布在 [Laficia/DalamudPlugins](https://github.com/Laficia/DalamudPlugins) 的 `main/pluginmaster.json`。本仓库根目录的 `pluginmaster.json` 仅保留旧订阅换源提示，切勿写入可安装插件条目。

## 发布 RankA/S Helper

1. 在 `main` 分支完成构建与校验，运行 `./scripts/Prepare-Release.ps1` 生成安装包 `latest.zip`、校验文件与单条 `manifest.json`。
2. 在本仓库创建对应版本标签 `v<版本号>` 的 GitHub Release 并上传 `latest.zip` 与 `SHA256SUMS.txt`。
3. 将更新后的清单写入 `Laficia/DalamudPlugins` 的 `plugins/RankA-helper/manifest.json`，运行主库 `scripts/Sync-Feeds.ps1` 推送正式订阅。

## 发布 LuckyStarMOGAI

1. 在 `LuckyStarMOGAI/` 目录运行 `./scripts/Prepare-Release.ps1 -Version <版本号> -Changelog "<一句话改动说明>"`。
2. 在本仓库创建标签 `luckystarmogai-v<版本号>` 的 Release 并上传产物（保持 AGPL 源码包与许可附件随版提供）。
3. 更新 `Laficia/DalamudPlugins` 的 `plugins/LuckyStarMOGAI/manifest.json` 并运行主库 `scripts/Sync-Feeds.ps1`。
