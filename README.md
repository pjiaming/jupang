# 句旁 Jupang

一款轻量的 Windows 划词工具。选中文字，即可在旁边翻译、解释或复制；解释后还能继续追问。

![句旁的翻译、解释和划词浮条](assets/preview.png)

## 功能

- **划词翻译**：默认中英互译，也可选择日语、韩语、法语、德语、西班牙语、俄语等目标语言。
- **解释与追问**：首答简洁，支持继续对话、重新生成和逐条复制。
- **直接复制**：复制已读取的选区，无需调用模型；支持部分网页的禁止复制场景。
- **自选模型**：支持 DeepSeek、OpenAI、Claude、Gemini 和自定义 OpenAI 兼容服务，可管理多条命名连接，并在保存前或管理页测试连接。
- **桌面交互**：浮条按钮可长按拖动排序，结果卡可拖动、置顶；支持明暗主题、跟随系统和开机启动。
- **及时响应**：翻译／解释立即展开加载卡，设置／管理也有可取消的加载窗口；界面未运行时修改主题或浮条顺序，无需启动界面进程。
- **轻量常驻**：C++ 原生浮条与托盘，结果卡和设置按需加载。本机交互后待机专用工作集约 9 MiB，实际占用随环境变化。

## 下载与使用

需要 **Windows 11 x64**，使用系统自带的 .NET Framework 4.8。

从 [Releases](https://github.com/pjiaming/jupang/releases/latest) 下载，选择一种方式：

| 方式 | 文件 | 使用方法 |
| --- | --- | --- |
| 安装版（推荐） | [Jupang-1.1.0-Windows-x64-Setup.exe](https://github.com/pjiaming/jupang/releases/download/v1.1.0/Jupang-1.1.0-Windows-x64-Setup.exe) | 双击安装，从桌面或开始菜单启动 |
| 免安装版 | [Jupang-1.1.0-Windows-x64-Portable.zip](https://github.com/pjiaming/jupang/releases/download/v1.1.0/Jupang-1.1.0-Windows-x64-Portable.zip) | 完整解压到固定文件夹，运行 `Jupang.exe` |

首次启动时，为连接起个名称，选择服务商，填写 **模型 ID** 和 **API Key**，然后点击「保存并使用」。模型 ID 使用服务商提供的 API 模型名称。自定义服务还需填写 HTTPS 基础地址。模型调用费用由对应服务商收取。

<details>
<summary>查看连接设置与模型管理示例</summary>

![连接表单和深色主题下的模型管理页，使用示例数据](assets/settings-preview.png)

</details>

用鼠标双击或拖选文字，点击浮条上的动作。解释卡底部可继续提问，**Enter 发送，Shift+Enter 换行**。右键托盘图标可暂停或恢复划词、管理模型、切换主题、设置开机启动或退出。

## 使用说明

- 支持网页、普通文本控件、VS Code 编辑区及终端等场景，取词效果取决于来源应用。系统接口读不到选区时，会尝试复制所选文字，并在剪贴板未被其他程序修改时恢复原内容。
- 密码框、图片、扫描 PDF 及无法选中或复制的受保护内容不支持。翻译和解释单次选区上限为 8,000 个 Unicode 码点，每次追问上限为 2,000 个。
- 点「原文」或在卡片内按 **Alt+O** 可对照本次选区，无需再次请求模型。单击复制图标可复制整条结果，也可以选中文字后按 **Ctrl+C**。
- 在正文上右键，或按住 **Ctrl** 滚动鼠标滚轮，即可调节字号。卡片获得焦点时也可以按 `Ctrl + 加号` 放大、`Ctrl + 减号` 缩小，按 **Ctrl+0** 恢复默认。字号保存在本机。
- 点方形停止按钮可中断生成，已经收到的内容仍可阅读。上翻多轮对话时，点顶部的「最新」可回到最后一条回答。
- 置顶后点击外部仍保留卡片。点右上角关闭按钮可清除本次问答。卡片获得焦点时，**Esc** 会优先收起菜单、取消重新生成确认或收起原文，再按可关闭卡片。
- 长按浮条按钮并左右拖动可预览新顺序，在浮条内松手保存，移出后松手取消。
- 在托盘菜单选择「暂停划词」可暂时停用取词和浮条，已置顶的卡片仍可使用。选择「恢复划词」或重启句旁即可恢复。
- 在「模型管理」按 **Ctrl+F** 搜索名称、模型、服务商或地址。切换连接后，需要再点一次「开始翻译」或「开始解释」才会向新模型发送当前选区。测试连接会发送固定短句，可能产生少量 API 费用。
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

# 构建并运行离线回归检查，使用模拟模型、模拟剪贴板和临时配置
powershell -ExecutionPolicy Bypass -File scripts\build.ps1 -Verify

# 生成安装包与免安装压缩包，输出到 releases/
powershell -ExecutionPolicy Bypass -File scripts\package.ps1
```

版本号统一取自 `src/Jupang/AssemblyInfo.cs`。构建脚本会在需要时下载 .NET Framework 开发引用和 Inno Setup 编译工具，缓存于 `.build/`。

## 许可证

本项目采用 [MIT](LICENSE) 许可证。安装工具及语言包的说明见[第三方声明](packaging/ThirdPartyNotices.txt)。
