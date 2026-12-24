using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

internal static class ReleaseCheck
{
    internal record Manifest(string Version, string Sha256);
    internal static Manifest Verify(byte[] document, byte[] signature, X509Certificate2 publisher)
    {
        using var key=publisher.GetRSAPublicKey();
        if(key is null || !key.VerifyData(document, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new CryptographicException("Invalid release signature");
        var data=JsonSerializer.Deserialize<Manifest>(document) ?? throw new InvalidDataException();
        if(!Version.TryParse(data.Version,out _) || Convert.FromHexString(data.Sha256).Length!=32)
            throw new InvalidDataException();
        return data;
    }
    internal static void Stage(Stream source,string target,Manifest release)
    {
        var part=target+"."+Guid.NewGuid().ToString("N")+".part";
        try{
            using(var copy=new FileStream(part, FileMode.CreateNew, FileAccess.ReadWrite,FileShare.None)){
                if(source.Length>524288000)throw new InvalidDataException();
                source.CopyTo(copy);
                copy.Position=0;
                if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(copy),Convert.FromHexString(release.Sha256)))
                    throw new InvalidDataException("Package hash mismatch");
            }
            File.Move(part,target,false);
        }finally{File.Delete(part);}
    }
    internal static async void OnShown(object? sender,EventArgs args)
    {
        if(sender is not Form window)return;
        bool english=Environment.GetCommandLineArgs().Contains("--en");
        var dir=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","..","Updates"));
        if(!File.Exists(Path.Combine(dir,"release.json")))return;
        try{
            var target=await Task.Run(()=>Check(dir));
            if(target!=null&&!window.IsDisposed)MessageBox.Show(window,
                (english?"Verified update saved. Close both apps and unpack into a new folder.":"Обновление проверено. Закройте приложения и распакуйте архив в новую папку.")+"\n"+target,"Remote Access");
        }catch(Exception ex){
            if(!window.IsDisposed)MessageBox.Show(window,(english?"Update rejected. ":"Обновление отклонено. ")+ex.Message,"Remote Access");
        }
    }
    static string? Check(string dir)
    {
        // The publisher identity is provisioned locally, never read from the release feed.
        var pin=Path.Combine(AppContext.BaseDirectory,"publisher.cer");
        if(!File.Exists(pin))throw new InvalidOperationException("publisher.cer missing");
        using var cert=X509CertificateLoader.LoadCertificateFromFile(pin);
        using var chain=new X509Chain();
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.3"));
        chain.ChainPolicy.RevocationMode=X509RevocationMode.Online;
        if(!chain.Build(cert))throw new CryptographicException("Untrusted code signing certificate");
        byte[] Read(string name){
            using var f=File.OpenRead(Path.Combine(dir,name));
            if(f.Length>16384)throw new InvalidDataException();
            var bytes=new byte[(int)f.Length]; f.ReadExactly(bytes);return bytes;
        }
        var release=Verify(Read("release.json"),Read("release.sig"),cert);
        if(Version.Parse(release.Version)<=typeof(ReleaseCheck).Assembly.GetName().Version)return null;
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RemoteAccess2","Updates");
        Directory.CreateDirectory(folder);
        var target=Path.Combine(folder,"RemoteAccess-"+release.Version+".zip");
        if(File.Exists(target))return null;
        using var source=File.OpenRead(Path.Combine(dir,"release.zip"));
        Stage(source,target,release);
        return target;
    }
}
