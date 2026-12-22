// refcheck <plugin.dll> <RevitAPI.dll> <RevitAPIUI.dll> : 插件 DLL 里引用的每个 Revit 类型/成员（按名字+签名）在目标年份的 API 里是否都存在
// refcheck --dump <out.txt> <RevitAPI.dll> <RevitAPIUI.dll> : 导出该年份的公开类型/成员清单（格式同 _apidiff/api_<年份>.txt，给 tools/api_year_scan.py 用）
using System.Collections.Immutable; using System.Reflection.Metadata; using System.Reflection.PortableExecutable; using System.Reflection.Metadata.Ecma335;
class P : ISignatureTypeProvider<string, object> {
  public MetadataReader R;
  public string GetArrayType(string e, ArrayShape s)=>e+"["+new string(',',s.Rank-1)+"]";
  public string GetByReferenceType(string e)=>e+"&";
  public string GetFunctionPointerType(MethodSignature<string> s)=>"fnptr";
  public string GetGenericInstantiation(string g, ImmutableArray<string> a)=>g+"<"+string.Join(",",a)+">";
  public string GetGenericMethodParameter(object c,int i)=>"!!"+i;
  public string GetGenericTypeParameter(object c,int i)=>"!"+i;
  public string GetModifiedType(string m,string u,bool r)=>u;
  public string GetPinnedType(string e)=>e;
  public string GetPointerType(string e)=>e+"*";
  public string GetPrimitiveType(PrimitiveTypeCode t)=>t.ToString();
  public string GetSZArrayType(string e)=>e+"[]";
  public string GetTypeFromDefinition(MetadataReader r,TypeDefinitionHandle h,byte k){var t=r.GetTypeDefinition(h);var n=r.GetString(t.Name);var ns=r.GetString(t.Namespace); if(t.GetDeclaringType() is var d && !d.IsNil) return GetTypeFromDefinition(r,d,k)+"/"+n; return ns.Length>0?ns+"."+n:n;}
  public string GetTypeFromReference(MetadataReader r,TypeReferenceHandle h,byte k){var t=r.GetTypeReference(h);var n=r.GetString(t.Name);var ns=r.GetString(t.Namespace); if(t.ResolutionScope.Kind==HandleKind.TypeReference) return GetTypeFromReference(r,(TypeReferenceHandle)t.ResolutionScope,k)+"/"+n; return ns.Length>0?ns+"."+n:n;}
  public string GetTypeFromSpecification(MetadataReader r,object c,TypeSpecificationHandle h,byte k)=>r.GetTypeSpecification(h).DecodeSignature(this,c);
}
static class M {
 static string Sig(MethodSignature<string> s)=>s.ReturnType+"("+string.Join(",",s.ParameterTypes)+")";
 static int Dump(string[] a){
  var lines=new List<string>();
  foreach(var api in a.Skip(2)){ var pe=new PEReader(File.OpenRead(api)); var r=pe.GetMetadataReader(); var p=new P{R=r};
   foreach(var th in r.TypeDefinitions){ var td=r.GetTypeDefinition(th); if(((int)td.Attributes&7)!=1) continue;
    var fn=p.GetTypeFromDefinition(r,th,0); lines.Add("T "+fn); try{ if(td.BaseType.Kind==HandleKind.TypeDefinition) lines.Add("B "+fn+" "+p.GetTypeFromDefinition(r,(TypeDefinitionHandle)td.BaseType,0)); }catch{} var seen=new HashSet<string>();
    foreach(var mh in td.GetMethods()){ var m=r.GetMethodDefinition(mh); var mn=r.GetString(m.Name); if(((int)m.Attributes&7)<4) continue;
     if(mn==".ctor"){ int n=0; foreach(var ph in m.GetParameters()) if(r.GetParameter(ph).SequenceNumber>0)n++; lines.Add($"C {fn}/{n}"); continue;}
     if(mn==".cctor")continue; if(seen.Add(mn)) lines.Add($"M {fn}.{mn}");
     // S 行：方法的参数个数和是否静态，给 tools/api_call_check.py 核对调用写法用（api_year_scan.py 不读）
     try{ int n=0; foreach(var ph in m.GetParameters()) if(r.GetParameter(ph).SequenceNumber>0)n++; var sg=m.DecodeSignature(p,null); lines.Add($"S {fn}.{mn}/{Math.Max(n,sg.ParameterTypes.Length)}/{(((int)m.Attributes&0x10)!=0?1:0)}/{sg.ParameterTypes.Count(x=>x.EndsWith("&"))}"); }catch{} }
    foreach(var ph in td.GetProperties()){ var mn=r.GetString(r.GetPropertyDefinition(ph).Name); if(seen.Add(mn)) lines.Add($"M {fn}.{mn}"); }
    foreach(var fh in td.GetFields()){ var f=r.GetFieldDefinition(fh); if(((int)f.Attributes&7)>=4){ var mn=r.GetString(f.Name); if(mn=="value__")continue; if(seen.Add(mn)) lines.Add($"M {fn}.{mn}"); } }
    foreach(var eh in td.GetEvents()){ var mn=r.GetString(r.GetEventDefinition(eh).Name); if(seen.Add(mn)) lines.Add($"M {fn}.{mn}"); } } }
  File.WriteAllLines(a[1],lines); return 0; }
 static int Main(string[] a){
  if(a.Length>0 && a[0]=="--dump") return Dump(a);
  var have=new HashSet<string>(); var types=new HashSet<string>(); var baseOf=new Dictionary<string,string>(); var own=new Dictionary<string,List<string>>();
  foreach(var api in a.Skip(1)){ var pe=new PEReader(File.OpenRead(api)); var r=pe.GetMetadataReader(); var p=new P{R=r};
   foreach(var th in r.TypeDefinitions){ var fn=p.GetTypeFromDefinition(r,th,0); types.Add(fn); var td=r.GetTypeDefinition(th); var lst=own[fn]=new List<string>();
    var bt=td.BaseType; if(!bt.IsNil){ try{ baseOf[fn]= bt.Kind==HandleKind.TypeDefinition? p.GetTypeFromDefinition(r,(TypeDefinitionHandle)bt,0) : bt.Kind==HandleKind.TypeReference? p.GetTypeFromReference(r,(TypeReferenceHandle)bt,0) : null; }catch{} }
    foreach(var mh in td.GetMethods()){ var m=r.GetMethodDefinition(mh); try{ lst.Add(r.GetString(m.Name)+Sig(m.DecodeSignature(p,null))); }catch{} }
    foreach(var fh in td.GetFields()){ var f=r.GetFieldDefinition(fh); try{ lst.Add(r.GetString(f.Name)+":"+f.DecodeSignature(p,null)); }catch{} } } }
  // 运行时按成员引用找方法时会沿继承链往上找（成员挪到基类不算破坏），所以每个类型都带上基类的成员
  foreach(var t in own.Keys){ var c=t; int guard=0; while(c!=null && guard++<20){ if(own.TryGetValue(c,out var ms)) foreach(var x in ms) have.Add(t+"::"+x); baseOf.TryGetValue(c,out c); } }
  var pe2=new PEReader(File.OpenRead(a[0])); var rr=pe2.GetMetadataReader(); var pp=new P{R=rr}; int bad=0; var seen=new HashSet<string>();
  bool IsRevit(TypeReferenceHandle h){ var t=rr.GetTypeReference(h); var s=t.ResolutionScope; while(s.Kind==HandleKind.TypeReference) s=rr.GetTypeReference((TypeReferenceHandle)s).ResolutionScope; if(s.Kind!=HandleKind.AssemblyReference) return false; var n=rr.GetString(rr.GetAssemblyReference((AssemblyReferenceHandle)s).Name); return n=="RevitAPI"||n=="RevitAPIUI"; }
  foreach(var th in rr.TypeReferences){ if(!IsRevit(th)) continue; var n=pp.GetTypeFromReference(rr,th,0); if(!types.Contains(n)&&seen.Add(n)){Console.WriteLine("缺类型 "+n);bad++;} }
  foreach(var mh in rr.MemberReferences){ var m=rr.GetMemberReference(mh); string owner;
   if(m.Parent.Kind==HandleKind.TypeReference){ if(!IsRevit((TypeReferenceHandle)m.Parent)) continue; owner=pp.GetTypeFromReference(rr,(TypeReferenceHandle)m.Parent,0); }
   else if(m.Parent.Kind==HandleKind.TypeSpecification){ continue; } else continue;
   var name=rr.GetString(m.Name); string key;
   if(m.GetKind()==MemberReferenceKind.Method) key=owner+"::"+name+Sig(m.DecodeMethodSignature(pp,null)); else key=owner+"::"+name+":"+m.DecodeFieldSignature(pp,null);
   if(!have.Contains(key)&&seen.Add(key)){Console.WriteLine("缺成员 "+key);bad++;} }
  return bad==0?0:1; } }
