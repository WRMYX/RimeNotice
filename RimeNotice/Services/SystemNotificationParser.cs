using System;
using System.Collections.Generic;
using System.Linq;
using RimeNotice.Models;
namespace RimeNotice.Services;
internal readonly record struct NotificationIdentity(uint Id,long CreatedUtcTicks);
internal readonly record struct ResolvedNotificationSource(string SourceName,string AppId);
internal readonly record struct CachedNotificationSource(bool Accepted,string SourceName,string AppId);
internal sealed record ParsedSystemNotice<TLogo>(string Key,string Sender,string Message,string SourceName,string AppId,TLogo? Logo,DateTimeOffset CreatedAt);
internal sealed class SystemNotificationParser<TLogo> {
 private readonly Dictionary<NotificationIdentity,CachedNotificationSource> _sources=new();
 private readonly Dictionary<string,TLogo?> _logos=new(StringComparer.OrdinalIgnoreCase);
 public int CachedSourceCount=>_sources.Count;
 public ParsedSystemNotice<TLogo>? Parse(uint id,DateTimeOffset createdAt,Func<ResolvedNotificationSource> readSource,Func<string?[]?> readTexts,Func<TLogo?> readLogo,out bool fromCache,Action<string,string?[]>? onRawTexts=null) {
  var identity=new NotificationIdentity(id,createdAt.UtcTicks);
  if(_sources.TryGetValue(identity,out var cached)){
   fromCache=true;
   if(!cached.Accepted)return null;
  }else{
   fromCache=false;
   var resolved=readSource();
   if(string.IsNullOrWhiteSpace(resolved.SourceName))return null;
   bool accepted=NotificationLayout.AcceptSource(resolved.SourceName,new());
   cached=new(accepted,resolved.SourceName,accepted?resolved.AppId:string.Empty);
   _sources[identity]=cached;
   if(!accepted)return null;
  }
  var rawTexts=readTexts();if(rawTexts is null)return null;
  string key=cached.SourceName+":"+id.ToString()+":"+createdAt.UtcTicks;
  onRawTexts?.Invoke(key,rawTexts);
  var texts=rawTexts.Where(t=>!string.IsNullOrWhiteSpace(t)).ToArray();
  if(texts.Length==0)return null;
  string logoKey=string.IsNullOrEmpty(cached.AppId)?cached.SourceName:cached.AppId;
  if(!_logos.TryGetValue(logoKey,out var logo)){
   logo=readLogo();
   if(logo is not null)_logos[logoKey]=logo;
  }
  return new(key,texts[0]!,string.Join("\n",texts.Skip(1)),cached.SourceName,cached.AppId,logo,createdAt);
 }
 public void RetainSources(IReadOnlySet<NotificationIdentity> activeIdentities) {
  if(_sources.Count==0)return;
  List<NotificationIdentity>? stale=null;
  foreach(var key in _sources.Keys){
   if(!activeIdentities.Contains(key))(stale??=new()).Add(key);
  }
  if(stale is null)return;
  foreach(var key in stale)_sources.Remove(key);
 }
 public void Clear(){_sources.Clear();_logos.Clear();}
}
