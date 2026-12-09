句旁 · 免安装版

需要 Windows 11 x64，使用系统自带的 .NET Framework 4.8。

开始使用
1. 将 ZIP 中的全部文件解压到一个固定文件夹，不要直接在压缩包内运行。
2. 双击 Jupang.exe。Jupang.Ui.exe 和 Jupang.Ui.exe.config 请保留在同一文件夹。
3. 首次使用填写自己的模型连接和 API Key。鼠标选中文字后，点击浮条上的翻译、解释或复制。

托盘菜单可管理模型、切换主题、设置开机启动和退出。
开机启动默认关闭；如需开启，请先将文件夹放到长期使用的位置，再勾选该项。

更新或移除
先从托盘退出句旁，更新时用新版全部文件覆盖原文件夹。
如果开启了开机启动，移动或删除文件夹前请先取消；移动后可从新位置重新勾选。

本机设置
连接、主题等设置保存在 %LOCALAPPDATA%\Jupang\connections.xml，Key 保存在 Windows 凭据管理器。
免安装版与安装版共用当前用户的设置；将文件夹复制到其他电脑不会带走模型设置和 Key。

当前程序未签名，Windows 可能提示未知发布者或 SmartScreen 警告。

开源仓库：https://github.com/pjiaming/jupang
本项目使用 MIT 许可证，详见 LICENSE.txt；第三方声明见 ThirdPartyNotices.txt。
