using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Text;

static class Bundle {
    public static string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HUNAUOneClick");
    static byte[] Bytes(string name){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var buffer=new MemoryStream()){s.CopyTo(buffer);return buffer.ToArray();}
    }
    public static string Text(string name){return Encoding.UTF8.GetString(Bytes(name)).TrimStart('\ufeff');}
    public static void Init(){
        AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>{
            var id=new AssemblyName(e.Name).Name;
            if(id=="Microsoft.Web.WebView2.Core"||id=="Microsoft.Web.WebView2.WinForms")return Assembly.Load(Bytes(id+".dll"));
            return null;
        };
    }
    public static string Loader(){
        string dir=Path.Combine(Root,"WebView2-4402-x64");
        Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,"WebView2Loader.dll");
        byte[] expected=Bytes("WebView2Loader.dll");
        if(!File.Exists(path))File.WriteAllBytes(path,expected);
        if(!expected.SequenceEqual(File.ReadAllBytes(path)))throw new InvalidDataException();
        return dir;
    }
}
