# 句旁 Jupang

一款轻量的 Windows 划词工具。选中文字，即可在旁边翻译、解释或复制；解释后还能继续追问。

![句旁的翻译、解释和划词浮条](assets/preview.png)

## 功能

- **划词翻译**：默认中英互译，也可选择日语、韩语、法语、德语、西班牙语、俄语等目标语言。
- **解释与追问**：首答简洁，支持继续对话、重新生成和逐条复制。
- **直接复制**：复制已读取的选区，无需调用模型；支持部分网页的禁止复制场景。
- **自选模型**：支持 DeepSeek、OpenAI、Claude、Gemini 和自定义 OpenAI 兼容服务，可管理多条命名连接。
- **桌面交互**：浮条按钮可长按拖动排序，结果卡可拖动、置顶；支持明暗主题、跟随系统和开机启动。
- **及时响应**：翻译／解释立即展开加载卡，设置／管理也有可取消的加载窗口；界面未运行时修改主题或浮条顺序，无需启动界面进程。
- **轻量常驻**：C++ 原生浮条与托盘，结果卡和设置按需加载。本机交互后待机专用工作集约 9 MiB，实际占用随环境变化。

## 下载与使用

需要 **Windows 11 x64**，使用系统自带的 .NET Framework 4.8。

从 [Releases](https://github.com/pjiaming/jupang/releases/latest) 下载，选择一种方式：

| 方式 | 文件 | 使用方法 |
| --- | --- | --- |
| 安装版（推荐） | [Jupang-1.0.3-Windows-x64-Setup.exe](https://github.com/pjiaming/jupang/releases/download/v1.0.3/Jupang-1.0.3-Windows-x64-Setup.exe) | 双击安装，从桌面或开始菜单启动 |
| 免安装版 | [Jupang-1.0.3-Windows-x64-Portable.zip](https://github.com/pjiaming/jupang/releases/download/v1.0.3/Jupang-1.0.3-Windows-x64-Portable.zip) | 完整解压到固定文件夹，运行 `Jupang.exe` |

首次启动时，为连接起个名称，选择服务商，填写自己的 **API Key** 和 **模型 ID**。模型 ID 使用服务商提供的 API 模型名称；自定义服务还需填写 HTTPS 基础地址。模型调用费用由对应服务商收取。

用鼠标双击或拖选文字，点击浮条上的动作。解释卡底部可继续提问：**Enter 发送，Shift+Enter 换行**。右键托盘图标可管理模型、切换主题、设置开机启动或退出。

## 使用说明

- 支持网页、普通文本控件、VS Code 编辑区及终端等场景，取词效果取决于来源应用。系统接口读不到选区时，会尝试复制所选文字，并在剪贴板未被其他程序修改时恢复原内容。
- 密码框、图片、扫描 PDF 及无法选中或复制的受保护内容不支持；翻译和解释单次选区上限为 8,000 个 Unicode 码点。
- 关闭结果卡会清除本次问答，不保存阅读历史。置顶后点击外部仍保留卡片，再次取消置顶即可恢复自动关闭。
- 当前程序未签名，Windows 可能显示未知发布者或 SmartScreen 提示。

## 本机数据与更新

模型连接和偏好保存在 `%LOCALAPPDATA%\Jupang\connections.xml`，API Key 保存在 **Windows 凭据管理器**。翻译或解释时仅向所选服务发送选中文字及动作指令；追问还会携带本次对话。单纯划词和复制不发送模型请求。

更新前先从托盘退出：安装版运行新版安装包，免安装版用新版全部文件覆盖原文件夹。已存模型设置会保留；复制程序到其他电脑需重新填写连接。免安装版开启开机启动后如需移动目录，请先取消，再从新位置重新开启。

安装版可从 Windows「设置 → 应用」卸载；免安装版退出后删除程序文件夹即可，已开启的开机启动请先取消。卸载保留连接和 Key；如需彻底清除，再删除上述配置目录及凭据管理器中以 `Jupang/` 开头的条目。

## 从源码构建

需要 Visual Studio Build Tools（MSBuild、C# 和 C++ x64 工具）及 Windows 10/11 SDK。在项目目录运行：

```powershell
# 构建程序，输出到 dist/
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# 生成安装包与免安装压缩包，输出到 releases/
powershell -ExecutionPolicy Bypass -File scripts\package.ps1
```

版本号统一取自 `src/Jupang/AssemblyInfo.cs`。构建脚本会在需要时下载 .NET Framework 开发引用和 Inno Setup 编译工具，缓存于 `.build/`。

## 许可证

本项目采用 [MIT](LICENSE) 许可证。安装工具及语言包的说明见[第三方声明](packaging/ThirdPartyNotices.txt)。
