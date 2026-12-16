param([Parameter(Mandatory)][string]$Client,[Parameter(Mandatory)][string]$OutDir)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Client).Path
$out=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
if(($out+'\').StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw '請指定庫外輸出目錄'}
$null=New-Item -ItemType Directory -Path $out -ErrorAction Stop
$allowed='cursor','data','font','jma','menu','pic','sound','sty','txt','upimg','voice'
$rows=foreach($f in Get-ChildItem -LiteralPath $root -File -Recurse -Force){
 $p=[IO.Path]::GetRelativePath($root,$f.FullName).Replace('\','/')
 if($f.Attributes -band [IO.FileAttributes]::ReparsePoint){continue}
 if($p.Contains('/')){if($p.Split('/')[0] -notin $allowed -or ($p -notmatch '^menu/Skins/(default|white)/[^/]+\.(bmp|jpg)$' -and $p -match 'account|passwd|password|token|session|maildata|save\.dat|\.log$')){continue}}
 elseif($p -notmatch '^(aLogin.exe|Main.exe|ijl15.dll|ogg.dll|vorbis(file)?.dll|rodraw2.dll|SERVER.INI|Sinfo.txt|Finfo.txt|isp1.dat|web0.dat|PackagesVersion_z.dat)$'.Replace('.','\.')){continue}
 $s=$f.OpenRead()
 try{
  $b=[byte[]]::new(16)
  $n=$s.Read($b,0,16)
  $s.Position=0
  $hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($s)).ToLowerInvariant()
 }finally{$s.Dispose()}
 $type=switch -Regex ([Convert]::ToHexString($b)){
 '^4D5A'{'MZ';break}
 '^52494646........57415645'{'RIFF/WAVE';break}
 '^52494646........41434F4E'{'RIFF/ACON';break}
 '^52494646........41564920'{'RIFF/AVI';break}
 '^4F676753'{'Ogg';break}
 '^424D'{'BMP';break}
 '^FFD8FF'{'JPEG';break}
 default{if(!$n){'empty'}else{'ext:'+ $f.Extension.ToLowerInvariant()}}
 }
 [pscustomobject]@{Path=$p;Size=$f.Length;Sha256=$hash;Type=$type}
}
$rows=$rows|Sort-Object Path
$rows|Export-Csv "$out/inventory.csv"
$rows|ConvertTo-Json|Set-Content "$out/inventory.json"
$diff=foreach($ref in Import-Csv "$PSScriptRoot/../docs/research/PC16_SOURCES.csv"){
 $local=$rows|Where-Object Path -eq "data/$($ref.FileName)"
 [pscustomobject]@{Source=$ref.FileName;ReferenceSHA256=$ref.Sha256;Path=$local.Path;SHA256=$local.Sha256;Size=$local.Size;Status=$(if(!$local){'absent'}elseif($local.Sha256 -ceq $ref.Sha256 -and $local.Size -eq [long]$ref.Size){'equal'}else{'variant'})}
}
$diff|Export-Csv "$out/compare.csv"
$diff|ConvertTo-Json|Set-Content "$out/compare.json"
