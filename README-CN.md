# RankA/S Helper 开发说明

## 编译

在仓库根目录执行：

```powershell
dotnet build HuntHelper.sln -c Debug
dotnet build HuntHelper.sln -c Release
dotnet run --project tests/HuntHelper.RegressionTests
dotnet run --project tests/HuntHelper.NavigationTests -c Release
dotnet run --project tests/HuntHelper.TabUiTests -c Release
dotnet run --project tests/HuntHelper.SharingTests/ShareCompatibility.csproj -c Release
```

仓库的 `Directory.Build.props` 在 SDK 解析引用路径前，将 Windows 下的 `DALAMUD_HOME` 设置为 `%APPDATA%\XIVLauncherCN\addon\Hooks\dev`。
因此普通编译命令直接引用国服目录；若需明确指定其他安装位置，使用命令行参数 `-p:DALAMUD_HOME=对应路径`。

完整安装包位于 `obj/package/RankA helper/latest.zip`，包含数据、语言资源及 MIT 许可。
