# HuntHelperCN 旧版迁移提示

这是 1.0.0.72 发布时为旧内部名制作的历史提示包，现已停止通过订阅分发。旧地址只显示独立的换源说明。已安装的插件不会因这次换源被替换。

请先停用旧插件，保留配置，再从[主库](https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json)启用 **RankA/S Helper**。首次迁移会补齐缺失文件。新版用户不需要安装提示包。

## 编译与验证

在本目录执行以下 PowerShell 命令。检查程序用国服卫月 ImGui 在离线进程中渲染窗口，模拟登录和剪贴板操作。

```powershell
dotnet build src/HuntHelperCN.csproj -c Release "-p:OutputPath=$(Join-Path (Get-Location) 'build')/"
dotnet run --project checks/Checks.csproj -c Release
```

历史附件 `HuntHelperCN-migration.zip` 仅作留档。后续发布请保留原库清单中的 `LaficiaRepoNotice` 提示，不要重新加入旧插件。
