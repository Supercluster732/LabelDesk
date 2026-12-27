# LabelDesk 手机盒标签工作台

Windows x64 桌面程序，面向 TSC TX610 600 dpi。支持从照片建立可编辑模板，离线识别条码和文字，按设备核对、批量预览及打印。内置华为畅享 100 Pro Max 75 × 50 mm v4 版式。

## 使用

从 [Releases](https://github.com/Supercluster732/LabelDesk/releases) 下载交付包，完整解压后运行程序目录内的 LabelDesk.exe。详见[操作指南](LabelDesk/assets/操作指南.html)。

- 安装 TX610 驱动。内置模板使用 HarmonyOS Sans SC Regular 2.400，字体需另装。
- Ctrl + O 导入照片，Ctrl + N 从照片和实际毫米尺寸制模，Ctrl + P 打开打印确认。
- 独立打印和 PNG 输出无需 BarTender。编辑或导出 BTW 使用 BarTender 2016 R2 TSC UltraLite。
- TEST 文件使用占位号码。打印前请核对每台设备的条码、规格与日期。解压包附有现场校准页。

## 从源码构建

使用 Windows x64、.NET 10 SDK 和 PowerShell 7，在仓库根目录运行以下命令。

~~~powershell
. .\tools\Env.ps1
dotnet restore Check
dotnet build Check -c Release --no-restore
dotnet run --project Check -c Release --no-build -- workflow
dotnet run --project LabelDesk -c Release
~~~

自包含发布需先还原 Windows 运行时。

~~~powershell
. .\tools\Env.ps1
dotnet restore LabelDesk -r win-x64 -p:SelfContained=true
.\tools\Publish.ps1 -Tag local
~~~

仓库包含离线 OCR 模型、脱敏模板和 2016 对象样式资源。PrepareRecords16.py 仅用于开发时从本地 TEST 底稿重建样式，日常构建无需底稿。第三方组件信息见 [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.txt)。

## 验证范围

workflow 使用合成数据。照片相关检查另需放在仓库同级 example 目录中的本地 JPG，部分对照检查还依赖开发机上的原始样本和交付文件。请勿提交真实照片、设备号码、单机输出、打印文件或本机配置。

本机已核对 2016 R2 文档重开、条码回读及 FILE: 端口输出点阵。现场精度、连续走纸及扫码效果须用打印件验证。
