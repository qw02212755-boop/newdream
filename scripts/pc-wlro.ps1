# 在儲存庫根目錄完成 Debug 建置及 pc-inventory 後執行。研究庫及輸出均留在庫外。
param([Parameter(Mandatory)][string]$Client,[Parameter(Mandatory)][string]$OutDir)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Client).Path
$out=(Resolve-Path -LiteralPath $OutDir).Path
if(($out+'\').StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw '不可寫入來源'}
$store=New-Item -ItemType Directory "$out/evidence"
$cli="$PSScriptRoot/../src/WloEngine.Admin/bin/Debug/net10.0/WloEngine.Admin.dll"
$inventory=Import-Csv "$out/inventory.csv"
$files=Import-Csv "$out/compare.csv" | Where-Object Size
$profiles='Item.Dat','Npc.Dat','Skill.dat','Talk.dat','Mark.dat','SceneData.Dat','Formula.dat','eve.Emg'
$summary=foreach($r in $files){
 if($r.Path -cnotin ($profiles|ForEach-Object {"data/$_"})){throw '來源名稱不符'}
 $source=Join-Path $root $r.Path
 $json=dotnet $cli --pc-evidence $store.FullName $source WLRO 本機唯讀盤點
 if($LASTEXITCODE){throw '解析失敗'}
 $report=$json|ConvertFrom-Json
 if($report.Sha256 -cne $r.SHA256 -or $report.Rows.Where({$null -ne $_.GameId}).Count){throw '來源異動或識別碼未經核准'}
 $name=Split-Path $r.Path -Leaf
 $json|Set-Content "$out/$name.json"
 $report.Rows|Select-Object Sha256,PhysicalIndex,Offset,Length,Field,TextOffset,Status,GameId|Export-Csv "$out/$name.csv"
 [pscustomobject]@{File=$name;Sha256=$report.Sha256;Width=$report.Width;Header=$report.HeaderSize;Encoding=$report.Encoding;Rows=$report.Rows.Count;ConfirmedText=$report.Rows.Where({$_.Status -eq 'FileTextConfirmed'}).Count;Conflicts=$report.Rows.Where({$_.Status -eq 'Conflict'}).Count}
}
$summary|Export-Csv "$out/summary.csv"
$summary|ConvertTo-Json|Set-Content "$out/summary.json"
$eventFile=$files|Where-Object Path -ceq 'data/eve.Emg'
if(!$eventFile){return}
$eventReport=Get-Content "$out/eve.Emg.json" -Raw|ConvertFrom-Json
if($eventReport.Encoding -ne 'Binary LE'){return}
$bytes=[IO.File]::ReadAllBytes((Join-Path $root $eventFile.Path))
if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) -ine $eventFile.SHA256){throw '事件來源異動'}
$styles=$inventory|Where-Object Path -match '^sty/\d+\.sty$'
$matchesByNumber=foreach($row in $eventReport.Rows){
 if($null -eq $row.PhysicalIndex){continue}
 $pos=12+10*$row.PhysicalIndex
 $word=[int]$bytes[$pos]+256*$bytes[$pos+1]
 foreach($asset in $styles.Where({[int][IO.Path]::GetFileNameWithoutExtension($_.Path) -eq $word})){
  [pscustomobject]@{Source=$eventFile.SHA256;Index=$row.PhysicalIndex;Offset=$pos;UInt16LE=$word;Path=$asset.Path;Target=$asset.Sha256;Status='NumericCoincidence';GameId=$null}
 }
}
$matchesByNumber|Export-Csv "$out/candidates.csv"
$matchesByNumber|ConvertTo-Json|Set-Content "$out/candidates.json"
