using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed class LocalSubagentEdit
    {
        internal const int TextLimit=24000;
        internal const string OutputInstruction=
            "Return one JSON object with a summary string and an edits array. " +
            "Each edit contains path and content strings. Copy the provided path exactly and supply its complete replacement text. " +
            "Only propose changes to the listed files. A listed file with exists=false may be created. Omit files that do not need changes.";
        internal readonly string Path,Content,ExpectedHash;
        LocalSubagentEdit(string path,string content,string expectedHash)
        {Path=path;Content=content;ExpectedHash=expectedHash;}

        internal static LocalSubagentEdit[] Parse(string response,IDictionary<string,string> scope,out string summary)
        {
            response=(response??"").Trim();
            if(response.StartsWith("```",StringComparison.Ordinal)&&response.EndsWith("```",StringComparison.Ordinal))
            {
                int line=response.IndexOf('\n');
                if(line>=0&&line<response.Length-3)response=response.Substring(line+1,response.Length-line-4).Trim();
            }
            if(response.Length>160000)throw InvalidProposal();
            var json=new JavaScriptSerializer{MaxJsonLength=160000,RecursionLimit=8};
            IDictionary<string,object> proposal;
            try{proposal=json.DeserializeObject(response) as IDictionary<string,object>;}
            catch(ArgumentException){throw InvalidProposal();}
            catch(InvalidOperationException){throw InvalidProposal();}
            summary=CodexRpcPeer.String(proposal,"summary").Trim();
            var edits=CodexRpcPeer.Value(proposal,"edits") as object[];
            if(summary.Length==0||edits==null||edits.Length>scope.Count)throw InvalidProposal();
            int remaining=TextLimit;
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var approved=new List<LocalSubagentEdit>();
            foreach(var raw in edits)
            {
                var edit=raw as IDictionary<string,object>;
                string path=CodexRpcPeer.String(edit,"path"),hash;
                string content=CodexRpcPeer.Value(edit,"content") as string;
                if(!scope.TryGetValue(path,out hash)||!seen.Add(path)||content==null||
                    content.IndexOf('\0')>=0||content.Length>remaining)throw InvalidProposal();
                remaining-=content.Length;
                approved.Add(new LocalSubagentEdit(scope.Keys.First(key=>String.Equals(key,path,StringComparison.OrdinalIgnoreCase)),content,hash));
            }
            return approved.ToArray();
        }

        static ApiException InvalidProposal()
        {return new ApiException(TextResources.Get("workDevice.development.invalidTarget"));}
    }
}
