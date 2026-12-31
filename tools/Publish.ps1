param([string]$Tag='preview')
. "$PSScriptRoot/Env.ps1"
if($Tag -notmatch '^[a-zA-Z0-9_-]+$'){throw 'Invalid release tag'}
$name="LabelDesk-win-x64-$Tag"
$out=Join-Path $root "release/$name"
if((Test-Path $out) -or (Test-Path "$out.zip")){throw 'Choose a fresh -Tag'}
if((Get-FileHash LabelDesk/Printing/Objects16.ld16).Hash -ne 'CA9F20FFF3B3CB3D7ACC1AA597DC74EC7324EE9F554EDA5737F2C11D85B0C273'){throw 'Unverified 2016 object styles'}
dotnet publish LabelDesk -c Release -r win-x64 --self-contained true --no-restore -p:DebugType=None -o $out
if($LASTEXITCODE){throw 'Publish failed'}
$notices=New-Item -ItemType Directory -Path "$out/licenses"
foreach($pkg in Get-ChildItem .work/nuget -Directory){
    if($pkg.Name -match 'macos|aspnetcore'){continue}
    foreach($v in Get-ChildItem $pkg.FullName -Directory){
        foreach($file in Get-ChildItem $v.FullName -File | Where-Object Name -Match '^(LICENSE|THIRD.PARTY|THIRDPARTY)'){
            Copy-Item $file.FullName "$notices/$($pkg.Name)-$($v.Name)-$($file.Name)"
        }
    }
}
$license=Get-Content .work/nuget/skiasharp.nativeassets.win32/*/THIRD-PARTY-NOTICES.txt -Raw
$match=[regex]::Match($license,'(?is)Apache License\s+Version 2\.0, January 2004.*?END OF TERMS AND CONDITIONS')
if(!$match.Success){throw 'Apache license missing'}
Set-Content "$notices/Apache-2.0.txt" $match.Value -Encoding utf8
@'
OpenCvSharp 4.13.0.20260627 and OpenCV — Apache-2.0. https://github.com/shimat/opencvsharp
ZXing.Net 0.16.11 — Apache-2.0. https://github.com/micjahn/ZXing.Net
PaddleOCR PP-OCRv4 Chinese detection and recognition, ONNX models from rapidocr_onnxruntime 1.4.4 — Apache-2.0.
https://github.com/PaddlePaddle/PaddleOCR
https://github.com/RapidAI/RapidOCR
See the adjacent license and notice files for .NET, ONNX Runtime, HarfBuzzSharp and SkiaSharp.
HarmonyOS Sans Fonts (SC Regular and Bold), Copyright 2021 Huawei Device Co., Ltd.
See assets/HarmonyOS-Sans-LICENSE.txt for the HarmonyOS Sans Fonts License Agreement.
Other fonts, printer drivers and BarTender are installed separately and are not distributed here.
'@ | Set-Content "$notices/README.txt" -Encoding utf8
foreach($p in 'LabelDesk.exe','hostfxr.dll','coreclr.dll','onnxruntime.dll','OpenCvSharpExtern.dll','libSkiaSharp.dll','libHarfBuzzSharp.dll','assets/操作指南.html','assets/HarmonyOS-Sans-LICENSE.txt','assets/Enjoy100.tlabel','assets/ocr/ch_PP-OCRv4_det_infer.onnx','assets/ocr/ch_PP-OCRv4_rec_infer.onnx'){
    if(!(Test-Path "$out/$p" -PathType Leaf)){throw "Missing $p"}
}
$bad=Get-ChildItem $out -File -Recurse | Where-Object Name -Match '\.(prn|png|jpe?g|btw|pdb|log)$|^printer.json$'
if($bad){throw "Unexpected file $bad"}
[IO.Compression.ZipFile]::CreateFromDirectory($out,"$out.zip",[IO.Compression.CompressionLevel]::Fastest,$true)
Get-FileHash "$out.zip"
