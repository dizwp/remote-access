param(
 [Parameter(Mandatory)][string]$Thumbprint,
 [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$cert=Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.Thumbprint -eq $Thumbprint -and $_.HasPrivateKey } | Select-Object -First 1
if(!$cert -or !$cert.Verify()){ throw 'A trusted code-signing certificate is required' }
$key=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
if(!$key){throw 'RSA code-signing key required'}
if(Test-Path -LiteralPath $Destination){throw 'Choose a new destination'}
$out=New-Item -ItemType Directory -Path $Destination
$payload=New-Item -ItemType Directory -Path "$out/payload"
Copy-Item -LiteralPath "$root/Apps","$root/Room.html" -Destination $payload -Recurse
foreach($n in 'RemoteClient','RemoteServer'){
 $dir="$payload/Apps/$n"
 [IO.File]::WriteAllBytes("$dir/publisher.cer",$cert.RawData)
 foreach($ext in 'dll','exe'){
  $file="$dir/$n.$ext"
  $result=Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256
  if($result.Status -ne 'Valid'){throw "Signature error $file"}
 }
}
$ver=[Reflection.AssemblyName]::GetAssemblyName("$payload/Apps/RemoteClient/RemoteClient.dll").Version.ToString()
if($ver -ne [Reflection.AssemblyName]::GetAssemblyName("$payload/Apps/RemoteServer/RemoteServer.dll").Version.ToString()){throw 'Versions differ'}
Compress-Archive -Path "$payload/*" -DestinationPath "$out/release.zip"
$hash=(Get-FileHash "$out/release.zip" -Algorithm SHA256).Hash
$document=[Text.Encoding]::UTF8.GetBytes((@{Version=$ver;Sha256=$hash}|ConvertTo-Json -Compress))
try{$signature=$key.SignData($document,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)}finally{$key.Dispose()}
[IO.File]::WriteAllBytes("$out/release.sig",$signature)
[IO.File]::WriteAllBytes("$out/release.json",$document)
