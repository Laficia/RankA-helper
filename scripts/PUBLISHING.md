# 发布 RankA/S Helper

卫月显示名为 `RankA/S Helper`。更新匹配使用内部名 `RankA helper`，请保留这个值以及同名的 DLL、JSON 文件和原有订阅路径。

源码在默认分支 `source`。卫月一直从 `main/pluginmaster.json` 读取订阅清单，其中也有其他插件。现有根目录回退链接留在 `main`，供已保存旧地址的用户使用。

1. 本地开发和游戏测试沿用当前版本号。维护者确认推送后，将累计改动作为一次更新，使用比最近正式发布版高一号的版本号。已分配给本次更新的未发布版本号可以继续使用。按[编译说明](../README-CN.md)验证后，运行 `pwsh -File ./scripts/Prepare-Release.ps1 -Repository 'Laficia/RankA-helper'` 准备产物。
2. 用暂存目录的 `latest.zip`、插件 JSON 清单和 `SHA256SUMS.txt` 创建与源码提交对应的 GitHub Release。版本标签为 `v<版本号>`，公开说明只放安装入口和必要的用户提示。完整开发记录保存在本地。
3. 确认附件可匿名下载后，用暂存清单中的 `RankA helper` 条目同步原库、合集库及合集的单插件分支。合并时保留各分支最新的其他插件条目。从公开订阅核对版本、安装包校验值，以及 `Punchline` 和 `Description` 是否与新包一致。

需要固定回退版本时，将清单放在 `source` 分支的 [rollback/](../rollback/) 目录。现有 `main/rollback-*.json` 地址继续可用。

原库 `main` 的 `HuntHelperCN` 条目只用于旧版迁移，保留其独立版本及下载地址。更新正常插件时只替换 `RankA helper`。合集库和独立订阅只提供正常插件。详见[迁移提示工程](../legacy/HuntHelperCN/)。

## 通过 GitHub Actions 发布

也可从基于最新 `source` 的临时分支运行 [Publish CN release](../.github/workflows/publish.yml)。提交准备好的 `source.zip`、`latest.zip`、`SHA256SUMS.txt` 和暂存的 `pluginmaster.json`，然后在 Actions 下拉列表选中该分支。工作流验证安装包，发布源码和下载附件，最后更新 `main` 中的 `RankA helper` 条目。
