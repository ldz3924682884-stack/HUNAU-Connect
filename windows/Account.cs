using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Security.Cryptography;
using System.Windows.Forms;

static class Account {
    static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HUNAUOneClick","account.bin");
    public static bool Exists {get{return File.Exists(FileName);}}
    static void Wipe(byte[] b){if(b!=null)Array.Clear(b,0,b.Length);}
    internal static byte[] Pack(string user,string pass){
        if(string.IsNullOrWhiteSpace(user)||user.IndexOf('\0')>=0||string.IsNullOrEmpty(pass))throw new ArgumentException();
        var utf=new UTF8Encoding(false,true);
        int n=utf.GetByteCount(user);
        byte[] data=new byte[checked(n+1+utf.GetByteCount(pass))];
        try{
            utf.GetBytes(user,0,user.Length,data,0);
            utf.GetBytes(pass,0,pass.Length,data,n+1);
            return ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser);
        }finally{Wipe(data);}
    }
    internal static string[] Unpack(byte[] bytes){
        byte[] data=null;
        try{
            if(bytes==null||bytes.Length==0||bytes.Length>65536)return null;
            data=ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);
            int n=Array.IndexOf<byte>(data,0);
            if(n<1||n>=data.Length-1)return null;
            var utf=new UTF8Encoding(false,true);
            return new[]{utf.GetString(data,0,n),utf.GetString(data,n+1,data.Length-n-1)};
        }catch(CryptographicException){return null;}
        catch(ArgumentException){return null;}
        finally{Wipe(data);}
    }
    public static bool Usable(){var pair=Read();if(pair==null)return false;Array.Clear(pair,0,pair.Length);return true;}
    public static string[] Read(){
        byte[] bytes=null;
        try{
            if(!Exists||new FileInfo(FileName).Length>65536)return null;
            bytes=File.ReadAllBytes(FileName);
            return Unpack(bytes);
        }catch{return null;}
        finally{Wipe(bytes);}
    }
    static void Save(string user,string pass){
        string dir=Path.GetDirectoryName(FileName);
        Directory.CreateDirectory(dir);
        string temp=Path.Combine(dir,Path.GetRandomFileName());
        byte[] data=Pack(user,pass);
        bool created=false;
        try{
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;
                f.Write(data,0,data.Length);
                f.Flush(true);
            }
            if(Exists)File.Replace(temp,FileName,null);
            else File.Move(temp,FileName);
            created=false;
        }finally{
            Wipe(data);
            if(created)try{File.Delete(temp);}catch{}
        }
    }
    public static bool Setup(){
        Color ink=Color.FromArgb(18,41,65),blue=Color.FromArgb(9,91,157);
        using(var form=new Form())
        using(var font=new Font("Microsoft YaHei UI",10.5f))
        using(var titleFont=new Font("Microsoft YaHei UI",17,FontStyle.Bold)){
            form.Text="HUNAU 一键联网 · 账号设置";
            form.StartPosition=FormStartPosition.CenterScreen;
            form.FormBorderStyle=FormBorderStyle.FixedDialog;
            form.MaximizeBox=false;
            form.MinimizeBox=false;
            form.ClientSize=new Size(508,404);
            form.Font=font;form.ForeColor=ink;form.BackColor=Color.White;
            var title=new Label{Text="设置自动登录",Bounds=new Rectangle(28,18,452,40),Font=titleFont};
            var note=new Label{Text="账号和密码由 Windows 加密，保存在本机。\r\n自动填写仅限 https://sso.hunau.edu.cn 的认证页面。",Bounds=new Rectangle(30,65,450,52),ForeColor=Color.FromArgb(66,86,109)};
            var userLabel=new Label{Text="智慧湘农账号",Bounds=new Rectangle(30,126,450,24)};
            var user=new TextBox{Bounds=new Rectangle(30,152,448,30),MaxLength=256,TabIndex=0};
            var passLabel=new Label{Text="密码",Bounds=new Rectangle(30,196,450,24)};
            var pass=new TextBox{Bounds=new Rectangle(30,222,448,30),MaxLength=1024,UseSystemPasswordChar=true,TabIndex=1};
            var message=new Label{Text=Exists?"已保存账号。重新填写并保存会替换本机凭据。":"点击后会切换到 HUNAU。以后打开程序即可自动尝试登录。",Bounds=new Rectangle(30,272,448,48),ForeColor=blue};
            var save=new Button{Text="保存并连接",Bounds=new Rectangle(330,336,148,42),ForeColor=Color.White,BackColor=blue,FlatStyle=FlatStyle.Flat,TabIndex=2};
            var cancel=new Button{Text="取消",Bounds=new Rectangle(226,336,94,42),DialogResult=DialogResult.Cancel,TabIndex=3};
            var clear=new Button{Text="清除本机凭据",Bounds=new Rectangle(30,336,146,42),Enabled=Exists,TabIndex=4};
            save.FlatAppearance.BorderSize=0;
            form.Controls.AddRange(new Control[]{title,note,userLabel,user,passLabel,pass,message,save,cancel,clear});
            form.AcceptButton=save;form.CancelButton=cancel;
            form.AutoScaleDimensions=new SizeF(96,96);form.AutoScaleMode=AutoScaleMode.Dpi;
            clear.Click+=(s,e)=>{
                if(MessageBox.Show(form,"清除助手保存在本机的账号和密码？","确认清除",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                try{
                    File.Delete(FileName);
                    user.Clear();pass.Clear();clear.Enabled=false;
                    message.ForeColor=blue;message.Text="已清除助手保存的凭据。";
                }catch{message.ForeColor=Color.Firebrick;message.Text="清除失败，请检查本机文件权限。";}
            };
            save.Click+=(s,e)=>{
                message.ForeColor=Color.Firebrick;
                if(string.IsNullOrWhiteSpace(user.Text)||pass.TextLength==0){
                    message.Text="请填写账号和密码。";return;
                }
                try{
                    Save(user.Text.Trim(),pass.Text);
                    pass.Clear();form.DialogResult=DialogResult.OK;
                }catch{message.Text="无法加密保存凭据，未发起登录。";}
            };
            form.FormClosing+=(s,e)=>{pass.Clear();user.Clear();};
            return form.ShowDialog()==DialogResult.OK;
        }
    }
}

