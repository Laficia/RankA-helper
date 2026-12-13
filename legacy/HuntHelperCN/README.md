# HuntHelperCN 旧版迁移提示

这个独立插件为原订阅中 1.0.0.44 及更早版本提供迁移说明。玩家接受更新后，旧插件仅显示提示，不再注册命令或录制狩猎。它不读写玩家的配置、宏和车序。关闭提示后可从卫月的「打开」或「设置」再次查看。

请先停用旧插件，保留配置，再从[主库](https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json)启用 **RankA/S Helper**。首次迁移会补齐缺失文件。新版用户不需要安装提示包。

## 编译与验证

在本目录执行以下 PowerShell 命令。检查程序用国服卫月 ImGui 在离线进程中渲染窗口，模拟登录和剪贴板操作。

```powershell
dotnet build src/HuntHelperCN.csproj -c Release "-p:OutputPath=$(Join-Path (Get-Location) 'build')/"
dotnet run --project checks/Checks.csproj -c Release
```

提示包发布时使用独立附件 `HuntHelperCN-migration.zip`。只有原库 `main/pluginmaster.json` 保留该条目，名称和简介需明确标注迁移用途。
