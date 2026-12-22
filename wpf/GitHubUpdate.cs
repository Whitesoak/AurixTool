using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AurixDesktop
{
    internal sealed partial class GitHubUpdate
    {
        const string Repository="Whitesoak/AurixTool";
        internal const string Home="https://github.com/"+Repository;
        const string Package="AurixTool.zip";
        public string tag_name {get;set;}
        public bool prerelease {get;set;}
        public bool draft {get;set;}
        public sealed class Asset
        {
            public string name {get;set;}
            public string digest {get;set;}
            public string state {get;set;}
        }
        internal string Hash;
        public Asset[] assets {get;set;}
        public string Page {get{return "https://github.com/"+Repository+"/releases/tag/"+tag_name;}}
        public string Download {get{return "https://github.com/"+Repository+"/releases/download/"+tag_name+"/"+Package;}}

        internal static GitHubUpdate Parse(string json)
        {
            var release=new JavaScriptSerializer().Deserialize<GitHubUpdate>(json);
            Version version;
            if(release==null||release.draft||release.prerelease||release.assets==null||
               !Regex.IsMatch(release.tag_name??"", @"\Av[0-9]+\.[0-9]+\.[0-9]+\z")||
               !Version.TryParse(release.tag_name.Substring(1),out version)||
               version<=new Version(Paths.ReleaseVersion))return null;
            foreach(var asset in release.assets)
                if(asset!=null&&asset.name==Package&&asset.state=="uploaded"&&Regex.IsMatch(asset.digest??"",@"\Asha256:[0-9a-fA-F]{64}\z"))
                {release.Hash=asset.digest.Substring(7);return release;}
            return null;
        }

        internal static GitHubUpdate Latest()
        {
            var request=(HttpWebRequest)WebRequest.Create("https://api.github.com/repos/"+Repository+"/releases/latest");
            request.UserAgent="AurixTool/"+Paths.ReleaseVersion;
            request.Accept="application/vnd.github+json";
            request.Timeout=6000;
            request.ReadWriteTimeout=6000;
            request.AllowAutoRedirect=false;
            using(var response=request.GetResponse())
            using(var reader=new StreamReader(response.GetResponseStream()))
                return Parse(reader.ReadToEnd());
        }
    }
}
