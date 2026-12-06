using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using Windows.Storage.Streams;
namespace RimeNotice.Services;
public sealed record SourceNotice(string Key,string Sender,string Message,string SourceName,string AppId,RandomAccessStreamReference? Logo=null) { public DateTimeOffset? CreatedAt {get;init;} }
public sealed record SourceSnapshot(bool Ready,string Status,string Detail,IReadOnlyList<SourceNotice> Notices) { public string? AccessStatus {get;init;} }
public interface IMessageSource { Task<SourceSnapshot> PollAsync(CancellationToken token); }
public sealed class SystemNotificationSource : IMessageSource {
 private readonly SystemNotificationParser<RandomAccessStreamReference> _parser=new();
 public void ClearCache()=>_parser.Clear();
 public async Task<SourceSnapshot> PollAsync(CancellationToken token) {
  token.ThrowIfCancellationRequested();
  try {
  var listener=UserNotificationListener.Current;
  var access=listener.GetAccessStatus();ServiceDiagnostics.Set("通知权限",access.ToString());
  // Try the API in both distributions. Package identity is diagnostic information, not a precondition here.
  if(access!=UserNotificationListenerAccessStatus.Allowed){
   _parser.Clear();
   return new(false,
    access==UserNotificationListenerAccessStatus.Denied?"通知访问未获允许":"等待通知访问授权",
    access==UserNotificationListenerAccessStatus.Denied?"可尝试一次授权；若仍被拒绝，请在 Windows 设置允许访问，或选择 UIA 兼容接收。":"点击下方按钮请求通知访问。授权由 Windows 决定；失败时可手动选择 UIA 兼容接收。",[]){AccessStatus=access.ToString()};
  }
  var notifications=await listener.GetNotificationsAsync(NotificationKinds.Toast).AsTask(token);token.ThrowIfCancellationRequested();
  var ordered=notifications.OrderBy(n=>n.CreationTime).ToArray();
  bool capturing=DiagnosticCapture.Active;
  var result=new List<SourceNotice>();
  var activeIdentities=new HashSet<NotificationIdentity>(ordered.Length);
  foreach(var n in ordered)try {
   uint id=n.Id;
   var createdAt=n.CreationTime;
   activeIdentities.Add(new(id,createdAt.UtcTicks));
   global::Windows.ApplicationModel.AppDisplayInfo? displayInfo=null;
   var parsed=_parser.Parse(id,createdAt,
    readSource:()=>{
     var appInfo=n.AppInfo;
     if(appInfo is null)return new("","");
     displayInfo=appInfo.DisplayInfo;
     if(displayInfo is null)return new("","");
     string source=displayInfo.DisplayName??"";
     if(string.IsNullOrWhiteSpace(source))return new("","");
     string appId="";
     if(RimeNotice.Models.NotificationLayout.AcceptSource(source,new())){
      try{appId=appInfo.AppUserModelId??"";}catch{appId="";}
     }
     return new(source,appId);
    },
    readTexts:()=>{
     var binding=n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
     return binding?.GetTextElements().Select(t=>t.Text).ToArray();
    },
    readLogo:()=>{
     try{
      var di=displayInfo??n.AppInfo?.DisplayInfo;
      return di?.GetLogo(new global::Windows.Foundation.Size(32,32));
     }
     catch(Exception ex){ServiceDiagnostics.Error("系统图标",ex);return null;}
    },
    out _,
    onRawTexts:capturing?(key,rawTexts)=>DiagnosticCapture.Write("source.raw",new{mode="system",key,creationTime=createdAt,observedAt=DateTimeOffset.UtcNow,texts=rawTexts.Select(t=>t is null?null:DiagnosticCapture.Text(t)).ToArray(),lengths=rawTexts.Select(t=>t?.Length??0).ToArray()}):null);
   if(parsed is not null)result.Add(new(parsed.Key,parsed.Sender,parsed.Message,parsed.SourceName,parsed.AppId,parsed.Logo){CreatedAt=parsed.CreatedAt});
  }catch(Exception ex){ServiceDiagnostics.Error("系统通知解析",ex);}
  _parser.RetainSources(activeIdentities);
  return new(true,"系统通知接口已就绪","已获授权并完成通知读取；等待新的 QQ 通知。关闭设置窗口后仍继续接收。",result){AccessStatus="Allowed"};
  }catch(OperationCanceledException)when(token.IsCancellationRequested){throw;}
  catch(Exception ex){ServiceDiagnostics.Error("系统通知接口",ex);return new(false,"系统通知接口暂不可用",$"{ex.GetType().Name} / 0x{ex.HResult:X8}。可尝试授权或选择 UIA 兼容接收；详情见调试诊断。",[]){AccessStatus="Error"};}
 }
}
