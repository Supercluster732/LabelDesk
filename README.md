# LabelDesk V2.0.3 手机盒标签工作台

Windows x64 桌面程序，面向 TSC TX610 600 dpi。支持从照片建立可编辑模板，离线识别条码和文字，按设备核对、批量预览及打印。内置华为畅享 100 Pro Max 75 × 50 mm v5 版式。V2.0 优先使用程序自身的 600 dpi PNG 导出和可编辑的 .tlabel 模板。

## 使用

将 V2.0.3 Windows x64 交付包完整解压，运行目录内的 LabelDesk.exe。详见[操作指南](LabelDesk/assets/操作指南.html)。

- **套用模板**　先在“新照片使用”中指定模板，或保留自动匹配。Ctrl + O 导入一张或多张照片。未匹配的照片会留在队列中，可在“本张模板”里单独选择。校正四角和重新识别保留绑定。更换照片时重新找纸边，同一张照片切换模板时保留手调四角。
- **制作模板**　Ctrl + N 打开独立制模页，选择一张样图并填写实际宽高。需要时勾选“生成前手动核对四角”。点击“生成模板草稿”后检查纸边、文字和条码。校正参考图保留版式。
- 支持深底浅字、白底黑条和反色条码、Code 128 B 与紧凑编码、EAN-13 两种数字样式和二维码。IMEI、S/N、MEID、EID 可以按行或分栏排布，条码上方或旁边的文字与条码使用同一字段。
- 在“新模板草稿”或“编辑模板”页调节原图叠加，逐项检查橙色标记。到“纸张与数据”调整本次 PNG 的字段值，点“导出 PNG”生成 600 dpi 单色图片。75 × 50 mm 对应 1772 × 1181 像素。
- **逐项核对**　对照右侧原图局部，确认内容和位置，点“确认，继续下一项”。点“待核对”可跳过本项。固定文字随模板保存，当前 PNG 的值只影响本次预览和导出。展开“高级调整”可修改位置、字体、条码和字段绑定。
- **模板库**　逐项勾选或全选搜索结果，可批量导出、移除。在“已移除”勾选并恢复。搜索时保留已选项，切换分组清空选择。移除保留历史版本和队列绑定，新照片只会匹配可用模板。
- 新制模板按原图字形和间距选择全角、半角或附加空格。网址内部、串码和已保存的版式不做统一替换。遇到反光或字迹模糊，请放大检查。
- 新制一维码按照片测得的总宽排布黑条与间隙，所有边缘都落在整点上。属性中的“模块点数”允许 3.5 及以上的小数，输入整数可改为等宽模块。旧模板沿用原来的点数。二维码采用整数模块。
- 保存版本后到“模板库”导出 .tlabel。模板保留版式、字段和商品规格。设备号码、合格日期和照片留在本机，TEST 预览使用占位值。请勿直接用示例数据出货。
- 识别和 PNG 导出无需打印机或 BarTender。打印时另装 TX610 驱动，程序已内置鸿蒙黑体 HarmonyOS Sans SC 2.400（常规、粗体），换机无需安装。自选的其他字体需在目标电脑上安装。旧版 BTW 文档原样保留，V2.0 暂停其生成入口。

## 从源码构建

使用 Windows x64、.NET 10 SDK 和 PowerShell 7，在仓库根目录运行以下命令。

~~~powershell
. .\tools\Env.ps1
dotnet restore Check
dotnet build Check -c Release --no-restore
dotnet run --project Check -c Release --no-build -- workflow
dotnet run --project Check -c Release --no-build -- manage
dotnet run --project Check -c Release --no-build -- punctuation
dotnet run --project Check -c Release --no-build -- captions
dotnet run --project Check -c Release --no-build -- modules
dotnet run --project Check -c Release --no-build -- new-layouts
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

captions 检验文字左边缘与条码的相对位置，同时锁定右端和上下边缘。modules 以不同模块宽度、编码和占位值检验条码边界、全部模块中心和成图回读。new-layouts 使用独立生成的版式测试上下、侧边、分栏排布、混合底色和紧凑编码。photo-set 接受本机照片路径，可附加 --expected 与本机 JSON 核对清单，核对顺序、字段、图标、底色和条码摘要，检查模板重开后的像素。随后可用 photo-reuse 及相同的 --expected 清单和输入重测，程序只在测试副本上模拟审核，复核同库多模板匹配、错序拒绝和再次导出的像素。

另可运行 `Check boundaries <本机单列条码原图>` 检查 1280 × 1706 实拍和四组几何变换的纸边交点。用 `Check gui <本机未匹配样图>` 在独立配置中检查实际 WPF 导入、手调四角、模板绑定、换图、重新识别和新模板导出。原始样本不随项目分发。

manage 验证多选、移除、重启恢复、保留队列绑定与逐项核对。punctuation 测试标点宽度、空格、网址和串码。再传入 boundaries 使用的同一张原图，可按实拍与导出图的墨迹检查网址前后位置及冒号两侧间距。

识别结果受照片分辨率、裁边、反光和字体影响。软件回读能检验生成的编码，原照内容与字段绑定仍需对照。实体打印、走纸与扫码效果需用实机验证。
