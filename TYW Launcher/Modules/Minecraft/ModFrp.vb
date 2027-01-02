Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Text
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>FRP 隧道服务商。</summary>
Public Enum FrpProvider
    Custom = 0
    ChmlFrp = 1
    OpenFrp = 2
    SakuraFrp = 3
    NatApp = 4
    MeFrp = 5
End Enum

''' <summary>一条 FRP 隧道的信息（统一自各服务商 API 或本地自定义配置）。</summary>
Public Class FrpTunnelInfo
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public Property Node As String = ""
    Public Property NodeId As String = ""
    Public Property ProxyType As String = "tcp"
    Public Property LocalIp As String = "127.0.0.1"
    Public Property LocalPort As Integer = 25565
    Public Property RemoteHost As String = ""
    Public Property RemotePort As Integer = 0
    Public Property RemoteDomain As String = ""
    Public Property Online As Boolean = False
    Public Property Enabled As Boolean = True
    Public Property Raw As JToken = Nothing
    Public Property FromLocal As Boolean = False

    ''' <summary>可直接分享给朋友的公网连接地址。</summary>
    Public ReadOnly Property Address As String
        Get
            If Not String.IsNullOrWhiteSpace(RemoteDomain) Then
                If RemotePort > 0 Then Return RemoteDomain & ":" & RemotePort
                Return RemoteDomain
            End If
            If String.IsNullOrWhiteSpace(RemoteHost) Then Return ""
            If RemotePort > 0 AndAlso Not RemoteHost.Contains(":") Then Return RemoteHost & ":" & RemotePort
            Return RemoteHost
        End Get
    End Property

    Public ReadOnly Property DisplayName As String
        Get
            Return If(String.IsNullOrWhiteSpace(Name), Id, Name)
        End Get
    End Property
End Class

''' <summary>创建隧道时的表单数据。</summary>
Public Class FrpTunnelDraft
    Public Property Name As String = "TYW-Minecraft"
    Public Property Node As String = ""
    Public Property NodeId As String = ""
    Public Property ProxyType As String = "tcp"
    Public Property LocalIp As String = "127.0.0.1"
    Public Property LocalPort As Integer = 25565
    Public Property RemotePort As Integer = 0
    Public Property RemoteHost As String = ""
    Public Property Domain As String = ""
    Public Property Encryption As Boolean = False
    Public Property Compression As Boolean = False
End Class

''' <summary>FRP 配置，每个服务商独立持久化到 FRP\config\&lt;provider&gt;.json。</summary>
Public Class FrpSettings
    Public Property Provider As FrpProvider = FrpProvider.Custom
    Public Property Token As String = ""
    <Obsolete("frpc 现由启动器自动下载，此字段仅用于兼容旧配置")>
    Public Property FrpcPath As String = ""
    Public Property ServerAddress As String = ""
    Public Property ServerPort As Integer = 7000
    Public Property User As String = ""
    Public Property TunnelName As String = "minecraft"
    Public Property ProxyType As String = "tcp"
    Public Property LocalIp As String = "127.0.0.1"
    Public Property LocalPort As Integer = 25565
    Public Property RemotePort As Integer = 0
    Public Property SelectedTunnelId As String = ""
    Public Property ChmlNode As String = ""
    Public Property ChmlTunnelNames As String = ""
    Public Property NatAppName As String = ""
    Public Property FrpcVersion As String = ""
End Class

''' <summary>服务端分发的 frpc / 联机拓展目录。</summary>
Public Class FrpCatalog
    Public Property UpdatedAt As DateTime = DateTime.MinValue
    Public Property Frpc As Dictionary(Of String, FrpCatalogItem) = New Dictionary(Of String, FrpCatalogItem)(StringComparer.OrdinalIgnoreCase)
    Public Property Extensions As List(Of FrpCatalogExtension) = New List(Of FrpCatalogExtension)()
End Class

Public Class FrpCatalogItem
    Public Property Url As String = ""
    Public Property Sha256 As String = ""
    Public Property Version As String = ""
    Public Property Args As String = ""
End Class

Public Class FrpCatalogExtension
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public Property Url As String = ""
    Public Property Sha256 As String = ""
    Public Property Version As String = ""
End Class

''' <summary>
''' FRP 内网穿透管理：支持自定义 FRP、CHMLFrp、OpenFrp、樱花 Frp、NatApp（联网拓展）。
''' frpc / natapp 客户端由启动器按需自动从服务端下载，不需要用户手动选择；
''' 各服务商均可通过开放 API 拉取、创建、删除隧道。
''' </summary>
Public Module ModFrp

    ''' <summary>旧版单文件配置（仅用于一次性迁移到按服务商独立配置）。</summary>
    Private ReadOnly Property LegacySettingsPath As String
        Get
            Return Paths.AppDataThenName & "FrpSettings.json"
        End Get
    End Property

    Private ReadOnly Property WorkFolder As String
        Get
            Return Paths.AppDataThenName & "FRP\"
        End Get
    End Property

    ''' <summary>每个服务商独立的配置文件路径。</summary>
    Private Function SettingsPath(Provider As FrpProvider) As String
        Return WorkFolder & "config\" & FrpProviderKey(Provider) & ".json"
    End Function

    Private Function ProviderFolder(Provider As FrpProvider) As String
        Return WorkFolder & FrpProviderKey(Provider) & "\"
    End Function

    ''' <summary>每条隧道独立生成的 frpc 配置文件路径，避免不同服务商/隧道互相覆盖。</summary>
    Public Function FrpTunnelConfigPath(Provider As FrpProvider, Tunnel As FrpTunnelInfo, IsLegacyIni As Boolean) As String
        Dim Key = If(Tunnel Is Nothing, "default", If(Not String.IsNullOrWhiteSpace(Tunnel.Id), Tunnel.Id, Tunnel.DisplayName))
        Dim Safe As New StringBuilder()
        For Each Ch As Char In Key
            If Char.IsLetterOrDigit(Ch) OrElse Ch = "-"c OrElse Ch = "_"c Then
                Safe.Append(Ch)
            Else
                Safe.Append("_"c)
            End If
        Next
        Dim Name = Safe.ToString()
        If Name.Length > 60 Then Name = Name.Substring(0, 60)
        If String.IsNullOrWhiteSpace(Name) Then Name = "tunnel"
        Return ProviderFolder(Provider) & "configs\" & Name & If(IsLegacyIni, ".ini", ".toml")
    End Function

    Private ReadOnly Property LocalTunnelsPath As String
        Get
            Return ProviderFolder(FrpProvider.Custom) & "tunnels.json"
        End Get
    End Property

    Private ReadOnly Property CatalogCachePath As String
        Get
            Return WorkFolder & "frp_catalog.json"
        End Get
    End Property

    ''' <summary>服务端分发基础地址（与启动器更新服务同源，公开源码不内置明文地址，由构建期注入）。</summary>
    Public ReadOnly Property FrpServerBase As String
        Get
            Dim S = ModSecret.ServerAddress
            If String.IsNullOrWhiteSpace(S) Then Return ""
            If Not S.EndsWith("/") Then S &= "/"
            Return S
        End Get
    End Property

    ''' <summary>读取指定服务商的独立配置；首次使用时从旧版单文件迁移对应令牌。</summary>
    Public Function FrpLoadSettings(Optional Provider As FrpProvider = FrpProvider.Custom) As FrpSettings
        Dim Path = SettingsPath(Provider)
        Try
            If FileUtils.Exists(Path) Then
                Dim Raw = FileUtils.ReadAsString(Path)
                If Not String.IsNullOrWhiteSpace(Raw) Then
                    Dim Data = JsonConvert.DeserializeObject(Of FrpSettings)(Raw)
                    If Data IsNot Nothing Then
                        Data.Provider = Provider
                        Return Data
                    End If
                End If
            End If
            '一次性迁移旧版 FrpSettings.json（避免老用户令牌丢失）
            If FileUtils.Exists(LegacySettingsPath) Then
                Dim LegacyRaw = FileUtils.ReadAsString(LegacySettingsPath)
                If Not String.IsNullOrWhiteSpace(LegacyRaw) Then
                    Dim Legacy = JsonConvert.DeserializeObject(Of FrpSettings)(LegacyRaw)
                    If Legacy IsNot Nothing AndAlso Legacy.Provider = Provider Then
                        Legacy.Provider = Provider
                        FrpSaveSettings(Legacy)
                        Return Legacy
                    End If
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取 " & FrpProviderName(Provider) & " 配置失败，使用默认配置")
        End Try
        Return New FrpSettings With {.Provider = Provider}
    End Function

    Public Sub FrpSaveSettings(Config As FrpSettings)
        If Config Is Nothing Then Return
        Try
            Dim Target = SettingsPath(Config.Provider)
            DirectoryUtils.Create(IO.Path.GetDirectoryName(Target))
            FileUtils.Write(Target, JsonConvert.SerializeObject(Config, Formatting.Indented))
        Catch ex As Exception
            Logger.Warn(ex, "保存 FRP 配置失败")
        End Try
    End Sub

    Public Function FrpProviderName(Provider As FrpProvider) As String
        Select Case Provider
            Case FrpProvider.ChmlFrp : Return "CHMLFrp"
            Case FrpProvider.OpenFrp : Return "OpenFrp"
            Case FrpProvider.SakuraFrp : Return "樱花 Frp"
            Case FrpProvider.NatApp : Return "NatApp"
            Case FrpProvider.MeFrp : Return "ME Frp"
            Case Else : Return "自定义 FRP"
        End Select
    End Function

    ''' <summary>服务商 key（用于服务端目录 / 本地缓存目录）。</summary>
    Public Function FrpProviderKey(Provider As FrpProvider) As String
        Select Case Provider
            Case FrpProvider.ChmlFrp : Return "chmlfrp"
            Case FrpProvider.OpenFrp : Return "openfrp"
            Case FrpProvider.SakuraFrp : Return "sakurafrp"
            Case FrpProvider.NatApp : Return "natapp"
            Case FrpProvider.MeFrp : Return "mefrp"
            Case Else : Return "custom"
        End Select
    End Function

    ''' <summary>是否支持通过 API 创建 / 删除隧道。</summary>
    Public Function FrpSupportsTunnelCrud(Provider As FrpProvider) As Boolean
        Return True
    End Function

    ''' <summary>当前进程架构标识。</summary>
    Private ReadOnly Property ArchKey As String
        Get
            Return If(Environment.Is64BitProcess, "x64", "x86")
        End Get
    End Property

    ''' <summary>客户端自动下载的本地路径（按架构分开，避免 x86 / x64 冲突）。</summary>
    Public Function FrpDefaultFrpcPath(Provider As FrpProvider) As String
        Dim Key = FrpProviderKey(Provider)
        Return WorkFolder & Key & "\frpc_" & ArchKey & ".exe"
    End Function

    ''' <summary>NatApp 拓展标记：只有加载了闭源拓展后才显示该服务商。</summary>
    Public Function FrpNatAppExtensionLoaded() As Boolean
        Return ModExt.IsLinkExtensionLoaded("com.tyw.frp.natapp")
    End Function

    ''' <summary>NatApp 不内置客户端与本地隧道，全部能力由闭源拓展提供。</summary>
    Private Sub FrpRequireNatAppExtension()
        If FrpNatAppExtensionLoaded() Then Return
        Throw New Exception("NatApp 属于闭源拓展功能，启动器不内置。请先在「设置 → 拓展」中联网安装并启用 com.tyw.frp.natapp 拓展包。")
    End Sub

    '---------- 远端目录（联网驱动，后续联机拓展只需更新服务端目录） ----------

    Private CachedCatalog As FrpCatalog = Nothing

    Public Function FrpLoadCatalog(Optional Force As Boolean = False) As FrpCatalog
        If Not Force AndAlso CachedCatalog IsNot Nothing AndAlso (DateTime.Now - CachedCatalog.UpdatedAt).TotalMinutes < 30 Then
            Return CachedCatalog
        End If
        If String.IsNullOrWhiteSpace(FrpServerBase) Then Return If(CachedCatalog, New FrpCatalog())
        Try
            Dim Url = FrpServerBase & "FRP/catalog.json"
            Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
            Req.Method = "GET"
            Dim Json = JObject.Parse(FrpHttp(Req))
            Dim Cat As New FrpCatalog With {.UpdatedAt = DateTime.Now}
            Dim FrpcToken = Json("frpc")
            If TypeOf FrpcToken Is JObject Then
                For Each Prop In CType(FrpcToken, JObject).Properties()
                    Dim v = Prop.Value
                    Cat.Frpc(Prop.Name) = New FrpCatalogItem With {
                        .Url = JStr(v, "url"),
                        .Sha256 = JStr(v, "sha256"),
                        .Version = JStr(v, "version"),
                        .Args = JStr(v, "args")}
                Next
            End If
            Dim ExtToken = TryCast(Json("extensions"), JArray)
            If ExtToken IsNot Nothing Then
                For Each Item In ExtToken
                    Cat.Extensions.Add(New FrpCatalogExtension With {
                        .Id = JStr(Item, "id"),
                        .Name = JStr(Item, "name"),
                        .Url = JStr(Item, "url"),
                        .Sha256 = JStr(Item, "sha256"),
                        .Version = JStr(Item, "version")})
                Next
            End If
            CachedCatalog = Cat
            DirectoryUtils.Create(WorkFolder)
            File.WriteAllText(CatalogCachePath, Json.ToString(Formatting.None), Encoding.UTF8)
            Return Cat
        Catch ex As Exception
            Logger.Warn(ex, "拉取 FRP 服务端目录失败，使用本地缓存")
            Try
                If File.Exists(CatalogCachePath) Then
                    Dim c = JsonConvert.DeserializeObject(Of FrpCatalog)(File.ReadAllText(CatalogCachePath, Encoding.UTF8))
                    If c IsNot Nothing Then Return c
                End If
            Catch
            End Try
            Return If(CachedCatalog, New FrpCatalog())
        End Try
    End Function

    '---------- HTTP 辅助 ----------

    Private Function FrpHttp(Request As HttpWebRequest, Optional Body As String = "") As String
        Request.Timeout = 20000
        Request.ReadWriteTimeout = 20000
        Request.UserAgent = $"TYWLauncher/{VersionBaseName} (+https://tywmc.cn)"
        Request.Accept = "application/json, text/plain, */*"
        Request.Headers(HttpRequestHeader.CacheControl) = "no-cache"
        If Not String.IsNullOrEmpty(Body) Then
            Request.ContentType = "application/json; charset=utf-8"
            Dim Bytes = Encoding.UTF8.GetBytes(Body)
            Request.ContentLength = Bytes.Length
            Using Stream = Request.GetRequestStream()
                Stream.Write(Bytes, 0, Bytes.Length)
            End Using
        End If
        Try
            Using Response = CType(Request.GetResponse(), HttpWebResponse)
                Using Reader As New StreamReader(Response.GetResponseStream(), Encoding.UTF8)
                    Return Reader.ReadToEnd()
                End Using
            End Using
        Catch ex As WebException
            '樱花 Frp 等服务商会把鉴权失败以 HTTP 500 + JSON {"code":401,"msg":"..."} 返回，
            '直接抛 WebException 只会看到「500 Internal Server Error」，必须读取响应体给出真实原因。
            Dim Resp = TryCast(ex.Response, HttpWebResponse)
            If Resp IsNot Nothing Then
                Dim Status = CInt(Resp.StatusCode)
                Dim ErrBody As String = ""
                Try
                    Using Reader As New StreamReader(Resp.GetResponseStream(), Encoding.UTF8)
                        ErrBody = Reader.ReadToEnd()
                    End Using
                Catch
                End Try
                Dim Msg As String = ""
                Try
                    Dim ErrJson = JObject.Parse(ErrBody)
                    Msg = JStr(ErrJson, "msg", "message", "error", "detail")
                Catch
                    Msg = ErrBody.Trim()
                End Try
                If Msg.Length > 300 Then Msg = Msg.Substring(0, 300)
                Dim Prefix = "HTTP " & Status
                If Status = 401 Then Prefix &= "（鉴权失败）"
                If String.IsNullOrWhiteSpace(Msg) Then Throw New Exception(Prefix & "：" & ex.Message, ex)
                Throw New Exception(Prefix & "：" & Msg, ex)
            End If
            Throw
        End Try
    End Function

    Friend Function JStr(Token As JToken, ParamArray Keys As String()) As String
        If Token Is Nothing Then Return ""
        For Each Key In Keys
            Dim Found = Token(Key)
            If Found IsNot Nothing AndAlso Found.Type <> JTokenType.Null Then
                Dim Text = Found.ToString().Trim()
                If Text <> "" Then Return Text
            End If
        Next
        Return ""
    End Function

    Private Function JInt(Token As JToken, ParamArray Keys As String()) As Integer
        Dim Text = JStr(Token, Keys)
        Dim Value As Integer
        If Integer.TryParse(Text, Value) Then Return Value
        Return 0
    End Function

    Private Function JBool(Token As JToken, ParamArray Keys As String()) As Boolean
        If Token Is Nothing Then Return False
        For Each Key In Keys
            Dim Found = Token(Key)
            If Found IsNot Nothing AndAlso Found.Type <> JTokenType.Null Then
                If Found.Type = JTokenType.Boolean Then Return CBool(Found)
                Dim Text = Found.ToString().Trim().ToLowerInvariant()
                If Text = "true" OrElse Text = "1" OrElse Text = "enable" OrElse Text = "online" Then Return True
                If Text = "false" OrElse Text = "0" OrElse Text = "disable" OrElse Text = "offline" Then Return False
            End If
        Next
        Return False
    End Function

    '---------- frpc / natapp 自动下载 ----------

    Private Function FrpDefaultDownloadUrl(Provider As FrpProvider) As String
        Dim Key = FrpProviderKey(Provider)
        Return FrpServerBase & "FRP/" & Key & "/frpc_" & ArchKey & ".exe"
    End Function

    ''' <summary>按服务商自动下载 frpc.exe（自定义模式下只从服务端下载）。绝不要求用户手动选文件。</summary>
    Public Function FrpEnsureFrpc(Provider As FrpProvider, Optional Token As String = "") As String
        If Provider = FrpProvider.NatApp Then FrpRequireNatAppExtension()
        If String.IsNullOrWhiteSpace(FrpServerBase) Then
            Throw New Exception("尚未配置 TYW 服务端地址，无法自动下载 frpc 客户端。")
        End If
        Dim Target = FrpDefaultFrpcPath(Provider)
        DirectoryUtils.Create(IO.Path.GetDirectoryName(Target))
        If File.Exists(Target) AndAlso New FileInfo(Target).Length > 65536 Then Return Target

        Dim Cat = FrpLoadCatalog()
        Dim Item As FrpCatalogItem = Nothing
        If Cat.Frpc.ContainsKey(FrpProviderKey(Provider)) Then Item = Cat.Frpc(FrpProviderKey(Provider))
        If Item Is Nothing AndAlso Provider <> FrpProvider.Custom AndAlso Cat.Frpc.ContainsKey("custom") Then
            Item = Cat.Frpc("custom")
        End If
        Dim PrimaryUrl = If(Item IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Item.Url),
                            Item.Url.Replace("{arch}", ArchKey),
                            FrpDefaultDownloadUrl(Provider))
        Dim BackupUrl = If(Provider = FrpProvider.Custom, FrpServerBase & "FRP/custom/frpc_" & ArchKey & ".exe",
                           FrpDefaultDownloadUrl(FrpProvider.Custom))

        Dim Urls As New List(Of String) From {PrimaryUrl}
        If BackupUrl <> PrimaryUrl Then Urls.Add(BackupUrl)
        '自定义 / ME Frp 优先服务端镜像，其他服务商可回退官方 frp 发布包
        If Provider <> FrpProvider.Custom AndAlso Provider <> FrpProvider.MeFrp Then
            Urls.Add("https://github.com/fatedier/frp/releases/latest/download/frp_0.64.0_windows_amd64.zip")
        End If

        Dim Temp = Target & ".downloading"
        If File.Exists(Temp) Then Try : File.Delete(Temp) : Catch : End Try
        Dim LastErr As Exception = Nothing
        For Each Url In Urls
            Try
                If Url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) Then
                    Dim ZipTemp = Target & ".zip"
                    NetDownloadByLoader(Url, ZipTemp)
                    Using Zip As System.IO.Compression.ZipArchive = System.IO.Compression.ZipFile.OpenRead(ZipTemp)
                        Dim Entry = Zip.Entries.FirstOrDefault(Function(e) e.Name.Equals("frpc.exe", StringComparison.OrdinalIgnoreCase))
                        If Entry Is Nothing Then Throw New Exception("压缩包内没有 frpc.exe")
                        Using S = Entry.Open()
                            Using D = New FileStream(Temp, FileMode.Create, FileAccess.Write)
                                S.CopyTo(D)
                            End Using
                        End Using
                    End Using
                    Try : File.Delete(ZipTemp) : Catch : End Try
                Else
                    NetDownloadByLoader(Url, Temp)
                End If
                If New FileInfo(Temp).Length < 65536 Then Throw New Exception("下载的文件过小，可能不是有效的 frpc 程序")
                If File.Exists(Target) Then File.Delete(Target)
                File.Move(Temp, Target)
                Logger.Info($"[FRP] 自动下载 {FrpProviderName(Provider)} 客户端完成：{Target}")
                Return Target
            Catch ex As Exception
                LastErr = ex
                Logger.Warn(ex, $"下载 {FrpProviderName(Provider)} frpc 失败：{Url}")
                Try
                    If File.Exists(Temp) Then File.Delete(Temp)
                Catch
                End Try
            End Try
        Next
        Throw New Exception("自动下载客户端失败（" & FrpProviderName(Provider) & "）：" &
                            If(LastErr IsNot Nothing, LastErr.Message, "服务端不可用") & vbCrLf &
                            "请确认服务端 " & FrpServerBase & "FRP\ 下已放置对应客户端。")
    End Function

    ''' <summary>兼容旧调用：解析实际可执行文件（不存在则自动下载）。</summary>
    Public Function FrpResolveFrpc(Config As FrpSettings) As String
        If Config Is Nothing Then Config = New FrpSettings()
        Return FrpEnsureFrpc(Config.Provider)
    End Function

    '---------- 隧道列表 ----------

    Public Function FrpFetchTunnels(Config As FrpSettings) As List(Of FrpTunnelInfo)
        If Config Is Nothing Then Config = New FrpSettings()
        Select Case Config.Provider
            Case FrpProvider.ChmlFrp : Return FrpFetchChml(Config)
            Case FrpProvider.OpenFrp : Return FrpFetchOpen(Config)
            Case FrpProvider.SakuraFrp : Return FrpFetchSakura(Config)
            Case FrpProvider.NatApp : Return FrpFetchNatApp(Config)
            Case FrpProvider.MeFrp : Return FrpFetchMeFrp(Config)
            Case Else : Return FrpFetchCustom()
        End Select
    End Function

    Private Function FrpFetchCustom() As List(Of FrpTunnelInfo)
        Dim Result As New List(Of FrpTunnelInfo)()
        Try
            If File.Exists(LocalTunnelsPath) Then
                Dim Raw = File.ReadAllText(LocalTunnelsPath, Encoding.UTF8)
                Dim Arr = TryCast(JToken.Parse(Raw), JArray)
                If Arr IsNot Nothing Then
                    For Each Item In Arr
                        Result.Add(New FrpTunnelInfo With {
                            .Id = JStr(Item, "id"),
                            .Name = JStr(Item, "name"),
                            .Node = JStr(Item, "node"),
                            .ProxyType = JStr(Item, "proxyType"),
                            .LocalIp = JStr(Item, "localIp"),
                            .LocalPort = JInt(Item, "localPort"),
                            .RemoteHost = JStr(Item, "remoteHost"),
                            .RemotePort = JInt(Item, "remotePort"),
                            .FromLocal = True,
                            .Enabled = True})
                    Next
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取本地自定义隧道失败")
        End Try
        Return Result
    End Function

    Private Sub FrpSaveCustomTunnels(List As List(Of FrpTunnelInfo))
        DirectoryUtils.Create(WorkFolder)
        Dim Arr As New JArray()
        For Each Item In List
            Arr.Add(New JObject From {
                {"id", Item.Id}, {"name", Item.Name}, {"node", Item.Node},
                {"proxyType", Item.ProxyType}, {"localIp", Item.LocalIp},
                {"localPort", Item.LocalPort}, {"remoteHost", Item.RemoteHost},
                {"remotePort", Item.RemotePort}})
        Next
        File.WriteAllText(LocalTunnelsPath, Arr.ToString(Formatting.Indented), Encoding.UTF8)
    End Sub

    Private Function FrpFetchChml(Config As FrpSettings) As List(Of FrpTunnelInfo)
        If String.IsNullOrWhiteSpace(Config.Token) Then Throw New Exception("请先填写 CHMLFrp 用户令牌（Token）")
        Dim Url = "https://cf-v2.uapis.cn/tunnel?token=" & Uri.EscapeDataString(Config.Token.Trim())
        Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
        Req.Method = "GET"
        Dim Json = JObject.Parse(FrpHttp(Req))
        If JStr(Json, "state") <> "success" Then Throw New Exception("CHMLFrp 返回错误：" & JStr(Json, "msg", "message"))
        Dim Result As New List(Of FrpTunnelInfo)()
        Dim Data = Json("data")
        If Data IsNot Nothing AndAlso Data.Type = JTokenType.Array Then
            For Each Item In CType(Data, JArray)
                Dim RemotePort = JInt(Item, "dorp", "remote_port")
                Dim Host = JStr(Item, "ip")
                Dim Domain = ""
                If RemotePort = 0 OrElse Host = "" Then
                    'dorp 可能是连接域名（HTTP/HTTPS 隧道）
                    Dim Dorp = JStr(Item, "dorp")
                    If Dorp.Contains(".") Then Domain = Dorp
                End If
                Result.Add(New FrpTunnelInfo With {
                    .Id = JStr(Item, "id", "name"),
                    .Name = JStr(Item, "name"),
                    .Node = JStr(Item, "node"),
                    .ProxyType = JStr(Item, "type"),
                    .LocalIp = JStr(Item, "localip", "local_ip"),
                    .LocalPort = JInt(Item, "nport", "local_port"),
                    .RemoteHost = Host,
                    .RemotePort = RemotePort,
                    .RemoteDomain = Domain,
                    .Online = JBool(Item, "state", "online"),
                    .Enabled = True,
                    .Raw = Item})
            Next
        End If
        Return Result
    End Function

    ''' <summary>获取 CHMLFrp 节点列表（名称、IP、状态），供创建隧道选择。</summary>
    Public Function FrpFetchChmlNodes(Config As FrpSettings) As List(Of JObject)
        Dim Result As New List(Of JObject)()
        If String.IsNullOrWhiteSpace(Config.Token) Then Return Result
        Dim Url = "https://cf-v2.uapis.cn/node?token=" & Uri.EscapeDataString(Config.Token.Trim())
        Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
        Req.Method = "GET"
        Dim Json = JObject.Parse(FrpHttp(Req))
        Dim Data = Json("data")
        If Data IsNot Nothing AndAlso Data.Type = JTokenType.Array Then
            For Each Item In CType(Data, JArray)
                If TypeOf Item Is JObject Then Result.Add(CType(Item, JObject))
            Next
        End If
        Return Result
    End Function

    Private Function FrpFetchOpen(Config As FrpSettings) As List(Of FrpTunnelInfo)
        If String.IsNullOrWhiteSpace(Config.Token) Then Throw New Exception("请先填写 OpenFrp 访问密钥（Token）")
        Dim Req = CType(WebRequest.Create("https://api.openfrp.net/frp/api/getUserProxies"), HttpWebRequest)
        Req.Method = "POST"
        Req.Headers(HttpRequestHeader.Authorization) = Config.Token.Trim()
        Dim Json = JObject.Parse(FrpHttp(Req, "{}"))
        If Not JBool(Json, "flag") Then Throw New Exception("OpenFrp 返回错误：" & JStr(Json, "msg", "message"))
        Dim Result As New List(Of FrpTunnelInfo)()
        Dim List = If(Json("data") IsNot Nothing, Json("data")("list"), Nothing)
        If List IsNot Nothing AndAlso List.Type = JTokenType.Array Then
            For Each Item In CType(List, JArray)
                Dim Connect = JStr(Item, "connectAddress", "connect_address")
                Dim RemotePort = JInt(Item, "remotePort", "remote_port")
                Dim RemoteHost = Connect
                If RemotePort > 0 AndAlso RemoteHost.Contains(":") Then
                    RemoteHost = RemoteHost.Substring(0, RemoteHost.LastIndexOf(":"c))
                End If
                Result.Add(New FrpTunnelInfo With {
                    .Id = JStr(Item, "id"),
                    .Name = JStr(Item, "proxyName", "name"),
                    .Node = JStr(Item, "friendlyNode", "node"),
                    .NodeId = JStr(Item, "nid"),
                    .ProxyType = JStr(Item, "proxyType", "type"),
                    .LocalIp = JStr(Item, "localIp", "local_ip"),
                    .LocalPort = JInt(Item, "localPort", "local_port"),
                    .RemoteHost = RemoteHost,
                    .RemotePort = RemotePort,
                    .Online = JBool(Item, "online"),
                    .Enabled = JBool(Item, "status"),
                    .Raw = Item})
            Next
        End If
        Return Result
    End Function

    ''' <summary>获取 OpenFrp 节点列表，供创建隧道选择。</summary>
    Public Function FrpFetchOpenNodes(Config As FrpSettings) As List(Of JObject)
        Dim Result As New List(Of JObject)()
        If String.IsNullOrWhiteSpace(Config.Token) Then Return Result
        Dim Req = CType(WebRequest.Create("https://api.openfrp.net/frp/api/getNodeList"), HttpWebRequest)
        Req.Method = "POST"
        Req.Headers(HttpRequestHeader.Authorization) = Config.Token.Trim()
        Dim Json = JObject.Parse(FrpHttp(Req, "{}"))
        Dim List = If(Json("data") IsNot Nothing, Json("data")("list"), Nothing)
        If List IsNot Nothing AndAlso List.Type = JTokenType.Array Then
            For Each Item In CType(List, JArray)
                If TypeOf Item Is JObject Then Result.Add(CType(Item, JObject))
            Next
        End If
        Return Result
    End Function

    ''' <summary>解析樱花 Frp 隧道的公网地址：export 为「类型|IPv4整数|端口」，http/https 用 remote 域名。</summary>
    Private Sub FrpSakuraParseAddress(Item As JToken, ByRef RemoteHost As String, ByRef RemotePort As Integer, ByRef RemoteDomain As String)
        RemoteHost = ""
        RemotePort = 0
        RemoteDomain = ""
        Dim TypeName = JStr(Item, "type").ToLowerInvariant()
        Dim Remote = JStr(Item, "remote")
        Dim Export = JStr(Item, "export")
        Dim Parts = Export.Split("|"c)
        If Parts.Length >= 3 Then
            Dim IpNum As Long
            If Long.TryParse(Parts(1), IpNum) AndAlso IpNum > 0 Then
                Try
                    RemoteHost = New IPAddress(IpNum).ToString()
                Catch
                End Try
            End If
            Integer.TryParse(Parts(2), RemotePort)
        End If
        If RemotePort = 0 AndAlso Integer.TryParse(Remote, RemotePort) Then
            '部分接口把 tcp/udp 的远程端口直接放在 remote 字段
        End If
        If TypeName = "http" OrElse TypeName = "https" Then
            If Remote.Contains(".") Then RemoteDomain = Remote
            RemoteHost = ""
            RemotePort = 0
        ElseIf String.IsNullOrWhiteSpace(RemoteHost) AndAlso Remote.Contains(".") Then
            RemoteDomain = Remote
        End If
    End Sub

    Private Function FrpFetchSakura(Config As FrpSettings) As List(Of FrpTunnelInfo)
        If String.IsNullOrWhiteSpace(Config.Token) Then Throw New Exception("请先填写 SakuraFrp 访问密钥（Access Token）")
        Dim Req = CType(WebRequest.Create("https://api.natfrp.com/v4/tunnels"), HttpWebRequest)
        Req.Method = "GET"
        Req.Headers(HttpRequestHeader.Authorization) = Config.Token.Trim()
        '官方 /v4/tunnels 成功时直接返回 JSON 数组，错误时为 HTTP 500 + {"code":401,"msg":"访问密钥无效"}
        Dim Root = JToken.Parse(FrpHttp(Req))
        If TypeOf Root Is JObject Then
            Dim Obj = CType(Root, JObject)
            Dim Code = JInt(Obj, "code")
            Dim Msg = JStr(Obj, "msg", "message", "error")
            If Code <> 0 AndAlso Code <> 200 Then
                Dim Hint = If(Msg.Contains("密钥") OrElse Code = 401,
                              "（请在樱花 Frp 面板「用户中心 → 访问密钥」复制 Access Token，不要填登录密码）", "")
                Throw New Exception("SakuraFrp 返回错误：" & If(Msg, "HTTP " & Code) & Hint)
            End If
        End If
        Dim Data As JToken = Root
        If TypeOf Data Is JObject Then
            Dim Obj = CType(Data, JObject)
            Data = If(Obj("data"), If(Obj("list"), If(Obj("tunnels"), Nothing)))
        End If
        Dim Result As New List(Of FrpTunnelInfo)()
        If TypeOf Data Is JObject AndAlso CType(Data, JObject)("list") IsNot Nothing Then Data = CType(Data, JObject)("list")
        If TypeOf Data Is JArray Then
            For Each Item In CType(Data, JArray)
                Dim Host As String = ""
                Dim Port As Integer = 0
                Dim Domain As String = ""
                FrpSakuraParseAddress(Item, Host, Port, Domain)
                Result.Add(New FrpTunnelInfo With {
                    .Id = JStr(Item, "id"),
                    .Name = JStr(Item, "name"),
                    .Node = JStr(Item, "node", "node_name"),
                    .ProxyType = JStr(Item, "type"),
                    .LocalIp = JStr(Item, "local_ip", "localIp"),
                    .LocalPort = JInt(Item, "local_port", "localPort"),
                    .RemoteHost = Host,
                    .RemotePort = Port,
                    .RemoteDomain = Domain,
                    .Online = JBool(Item, "online"),
                    .Enabled = JInt(Item, "status") <> 2,
                    .Raw = Item})
            Next
        End If
        Return Result
    End Function

    ''' <summary>获取樱花 Frp 节点列表（id → 名称），供创建隧道选择。</summary>
    Public Function FrpFetchSakuraNodes(Config As FrpSettings) As List(Of JObject)
        Dim Result As New List(Of JObject)()
        If String.IsNullOrWhiteSpace(Config.Token) Then Return Result
        Dim Req = CType(WebRequest.Create("https://api.natfrp.com/v4/nodes"), HttpWebRequest)
        Req.Method = "GET"
        Req.Headers(HttpRequestHeader.Authorization) = Config.Token.Trim()
        Dim Root = JToken.Parse(FrpHttp(Req))
        Dim Data As JToken = Root
        If TypeOf Root Is JObject Then
            Dim Obj = CType(Root, JObject)
            Data = If(Obj("data"), CType(Root, JToken))
        End If
        If TypeOf Data Is JObject Then
            For Each Prop In CType(Data, JObject).Properties()
                If TypeOf Prop.Value Is JObject Then
                    Dim o = CType(Prop.Value, JObject)
                    If o("id") Is Nothing Then o("id") = Prop.Name
                    Result.Add(o)
                End If
            Next
        ElseIf TypeOf Data Is JArray Then
            For Each Item In CType(Data, JArray)
                If TypeOf Item Is JObject Then Result.Add(CType(Item, JObject))
            Next
        End If
        Return Result
    End Function

    '---------- NatApp（纯闭源拓展，启动器不内置客户端或本地隧道） ----------

    Private Function FrpFetchNatApp(Config As FrpSettings) As List(Of FrpTunnelInfo)
        FrpRequireNatAppExtension()
        Dim Result As New List(Of FrpTunnelInfo)()
        If String.IsNullOrWhiteSpace(Config.Token) Then Return Result
        Dim Resp = ModExt.CallExtension("com.tyw.frp.natapp", "natapp.tunnels",
                                       New JObject From {{"token", Config.Token.Trim()}})
        Dim List As JArray = Nothing
        If Resp IsNot Nothing Then
            List = TryCast(Resp("tunnels"), JArray)
            If List Is Nothing Then List = TryCast(Resp("data"), JArray)
        End If
        If List Is Nothing Then Return Result
        For Each Item In List
            Dim Domain = JStr(Item, "domain", "custome_domain", "vip_domain")
            Dim Port = JInt(Item, "port", "remote_port", "tcp_port")
            Result.Add(New FrpTunnelInfo With {
                .Id = JStr(Item, "id", "tunnel_id", "authtoken"),
                .Name = JStr(Item, "name", "remark", "tunnel_name"),
                .Node = JStr(Item, "node", "server"),
                .ProxyType = If(JStr(Item, "protocol", "type"), "tcp"),
                .LocalIp = JStr(Item, "local_ip", "localaddr"),
                .LocalPort = JInt(Item, "local_port", "localport"),
                .RemoteDomain = Domain,
                .RemotePort = Port,
                .Online = JBool(Item, "online", "status"),
                .Enabled = True,
                .Raw = Item})
        Next
        Return Result
    End Function

    '---------- ME Frp（v5 开放 API） ----------

    Private Function MeFrpRequest(Config As FrpSettings, Url As String, Body As String) As JObject
        Dim Token = If(Config IsNot Nothing, If(Config.Token, ""), "").Trim().Trim(""""c, "'"c).Trim()
        '用户可能连带 "Bearer " 一起复制，去掉前缀避免拼成 "Bearer Bearer ..." 导致 401
        If Token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) Then Token = Token.Substring(7).Trim()
        If String.IsNullOrWhiteSpace(Token) Then Throw New Exception("请先填写 ME Frp 账户访问密钥（Token）")
        Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
        Req.Method = If(String.IsNullOrEmpty(Body), "GET", "POST")
        Req.Headers(HttpRequestHeader.Authorization) = "Bearer " & Token
        Try
            Dim Json = JObject.Parse(FrpHttp(Req, Body))
            Dim Code = JInt(Json, "code")
            If Code <> 0 AndAlso Code <> 200 Then
                Dim Msg = JStr(Json, "message", "msg", "error")
                Dim Hint = If(Code = 401, "：请在 ME Frp 个人中心获取「账户访问密钥（Token）」，只填密钥本体，不要填客户端鉴权密钥、frpToken 或登录密码", "")
                Throw New Exception("ME Frp 返回错误：" & If(Msg, "未知错误") & $"（{Code}）" & Hint)
            End If
            Return Json
        Catch ex As Exception
            If ex.Message.Contains("401") OrElse ex.Message.Contains("未认证") OrElse ex.Message.Contains("鉴权失败") Then
                Throw New Exception(ex.Message & "：请在 ME Frp 个人中心获取「账户访问密钥（Token）」，只填密钥本体，不要填 Bearer 前缀、客户端鉴权密钥或登录密码", ex)
            End If
            Throw
        End Try
    End Function

    Private Function FrpFetchMeFrp(Config As FrpSettings) As List(Of FrpTunnelInfo)
        Dim Json = MeFrpRequest(Config, "https://api.mefrp.com/api/auth/proxy/list?domainFormat=array", "")
        Dim Data = Json("data")
        Dim Nodes As New Dictionary(Of String, JObject)()
        If Data IsNot Nothing AndAlso TypeOf Data("nodes") Is JArray Then
            For Each N In CType(Data("nodes"), JArray)
                If TypeOf N Is JObject Then Nodes(JStr(N, "nodeId")) = CType(N, JObject)
            Next
        End If
        Dim Result As New List(Of FrpTunnelInfo)()
        If Data Is Nothing OrElse Not TypeOf Data("proxies") Is JArray Then Return Result
        For Each Item In CType(Data("proxies"), JArray)
            Dim NodeId = JStr(Item, "nodeId")
            Dim NodeName = NodeId
            Dim Host = ""
            If Nodes.ContainsKey(NodeId) Then
                Dim N = Nodes(NodeId)
                NodeName = JStr(N, "name", "hostname", "nodeId")
                Host = JStr(N, "hostname")
            End If
            Dim Domain = ""
            Dim DToken = Item("domain")
            If TypeOf DToken Is JArray AndAlso CType(DToken, JArray).Count > 0 Then
                Domain = JStr(CType(DToken, JArray)(0))
            ElseIf TypeOf DToken Is JObject Then
                Domain = JStr(DToken, "domain", "name")
            Else
                Domain = JStr(Item, "domain")
            End If
            If Domain = "[]" Then Domain = ""
            Result.Add(New FrpTunnelInfo With {
                .Id = JStr(Item, "proxyId"),
                .Name = JStr(Item, "proxyName", "name"),
                .Node = NodeName,
                .NodeId = NodeId,
                .ProxyType = JStr(Item, "proxyType", "type"),
                .LocalIp = JStr(Item, "localIp"),
                .LocalPort = JInt(Item, "localPort"),
                .RemoteHost = Host,
                .RemotePort = JInt(Item, "remotePort"),
                .RemoteDomain = Domain,
                .Online = JBool(Item, "isOnline"),
                .Enabled = Not JBool(Item, "isDisabled", "isBanned"),
                .Raw = Item})
        Next
        Return Result
    End Function

    ''' <summary>获取 ME Frp 节点列表（名称、hostname、nodeId），供创建隧道选择。</summary>
    Public Function FrpFetchMeFrpNodes(Config As FrpSettings) As List(Of JObject)
        Dim Result As New List(Of JObject)()
        If String.IsNullOrWhiteSpace(Config.Token) Then Return Result
        Dim Json = MeFrpRequest(Config, "https://api.mefrp.com/api/auth/proxy/list?domainFormat=array", "")
        Dim Nodes = Json("data")?("nodes")
        If TypeOf Nodes Is JArray Then
            For Each Item In CType(Nodes, JArray)
                If TypeOf Item Is JObject Then Result.Add(CType(Item, JObject))
            Next
        End If
        Return Result
    End Function

    ''' <summary>从 ME Frp 官方接口获取单条隧道的 frpc 配置（TOML / INI）。</summary>
    Public Function FrpMeFrpConfig(Config As FrpSettings, Tunnel As FrpTunnelInfo, LegacyIni As Boolean) As String
        Try
            Dim Body As New JObject From {
                {"proxyId", JIntFromString(Tunnel.Id)},
                {"format", If(LegacyIni, "ini", "toml")}}
            Dim Json = MeFrpRequest(Config, "https://api.mefrp.com/api/auth/proxy/config", Body.ToString(Formatting.None))
            Return JStr(Json("data"), "config")
        Catch ex As Exception
            Logger.Warn(ex, "从 ME Frp 拉取隧道配置失败，改用本地生成配置")
            Return ""
        End Try
    End Function

    '---------- 隧道创建 / 删除 ----------

    ''' <summary>创建隧道；返回创建后的说明文本。</summary>
    Public Function FrpCreateTunnel(Config As FrpSettings, Draft As FrpTunnelDraft) As String
        If Config Is Nothing OrElse Draft Is Nothing Then Throw New Exception("参数不完整")
        Select Case Config.Provider
            Case FrpProvider.Custom
                Dim List = FrpFetchCustom()
                If List.Any(Function(t) t.Name.Equals(Draft.Name, StringComparison.OrdinalIgnoreCase)) Then
                    Throw New Exception("已存在同名自定义隧道：" & Draft.Name)
                End If
                If String.IsNullOrWhiteSpace(Draft.RemoteHost) Then Draft.RemoteHost = Config.ServerAddress
                List.Add(New FrpTunnelInfo With {
                    .Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                    .Name = Draft.Name,
                    .Node = Draft.Node,
                    .ProxyType = If(String.IsNullOrWhiteSpace(Draft.ProxyType), "tcp", Draft.ProxyType.ToLowerInvariant()),
                    .LocalIp = If(String.IsNullOrWhiteSpace(Draft.LocalIp), "127.0.0.1", Draft.LocalIp),
                    .LocalPort = Draft.LocalPort,
                    .RemoteHost = Draft.RemoteHost,
                    .RemotePort = Draft.RemotePort,
                    .FromLocal = True})
                FrpSaveCustomTunnels(List)
                Return "已创建本地自定义隧道：" & Draft.Name

            Case FrpProvider.ChmlFrp
                If String.IsNullOrWhiteSpace(Config.Token) Then Throw New Exception("请先填写 CHMLFrp Token")
                If Draft.ProxyType.ToLowerInvariant() = "http" OrElse Draft.ProxyType.ToLowerInvariant() = "https" Then
                    If String.IsNullOrWhiteSpace(Draft.Domain) Then Throw New Exception("HTTP/HTTPS 隧道需要填写绑定域名")
                ElseIf Draft.RemotePort <= 0 Then
                    Throw New Exception("TCP/UDP 隧道需要填写远程端口")
                End If
                Dim Body As New JObject From {
                    {"token", Config.Token.Trim()},
                    {"tunnelname", Draft.Name},
                    {"node", Draft.Node},
                    {"porttype", Draft.ProxyType.ToLowerInvariant()},
                    {"localip", If(String.IsNullOrWhiteSpace(Draft.LocalIp), "127.0.0.1", Draft.LocalIp)},
                    {"localport", Draft.LocalPort},
                    {"encryption", Draft.Encryption},
                    {"compression", Draft.Compression},
                    {"extraparams", ""}}
                If Draft.ProxyType.ToLowerInvariant() = "http" OrElse Draft.ProxyType.ToLowerInvariant() = "https" Then
                    Body("banddomain") = Draft.Domain
                Else
                    Body("remoteport") = Draft.RemotePort
                End If
                Dim Req = CType(WebRequest.Create("https://cf-v2.uapis.cn/create_tunnel"), HttpWebRequest)
                Req.Method = "POST"
                Dim Json = JObject.Parse(FrpHttp(Req, Body.ToString(Formatting.None)))
                If JStr(Json, "state") <> "success" Then Throw New Exception("CHMLFrp 创建失败：" & JStr(Json, "msg", "message"))
                Return "CHMLFrp 隧道已创建：" & Draft.Name

            Case FrpProvider.OpenFrp
                If String.IsNullOrWhiteSpace(Config.Token) Then Throw New Exception("请先填写 OpenFrp 访问密钥")
                If String.IsNullOrWhiteSpace(Draft.NodeId) Then Throw New Exception("请先选择节点（节点 ID）")
                Dim Body As New JObject From {
                    {"node_id", JIntFromString(Draft.NodeId)},
                    {"name", Draft.Name},
                    {"type", Draft.ProxyType.ToLowerInvariant()},
                    {"local_addr", If(String.IsNullOrWhiteSpace(Draft.LocalIp), "127.0.0.1", Draft.LocalIp)},
                    {"local_port", Draft.LocalPort},
                    {"remote_port", Draft.RemotePort},
                    {"domain_bind", Draft.Domain},
                    {"dataGzip", Draft.Compression},
                    {"dataEncrypt", Draft.Encryption},
                    {"custom", ""}}
                Dim Req = CType(WebRequest.Create("https://api.openfrp.net/frp/api/newProxy"), HttpWebRequest)
                Req.Method = "POST"
                Req.Headers(HttpRequestHeader.Authorization) = Config.Token.Trim()
                Dim Json = JObject.Parse(FrpHttp(Req, Body.ToString(Formatting.None)))
                If Not JBool(Json, "flag") Then Throw New Exception("OpenFrp 创建失败：" & JStr(Json, "msg", "message"))
                Return "OpenFrp 隧道已创建：" & Draft.Name

            Case FrpProvider.SakuraFrp
                If String.IsNullOrWhiteSpace(Config.Token) Then Throw New Exception("请先填写 SakuraFrp 访问密钥")
                If String.IsNullOrWhiteSpace(Draft.NodeId) Then Throw New Exception("请先选择节点")
                Dim PType = Draft.ProxyType.ToLowerInvariant()
                Dim Body As New JObject From {
                    {"node", JIntFromString(Draft.NodeId)},
                    {"name", Draft.Name},
                    {"type", PType},
                    {"local_ip", If(String.IsNullOrWhiteSpace(Draft.LocalIp), "127.0.0.1", Draft.LocalIp)},
                    {"local_port", Draft.LocalPort}}
                '樱花 v4 接口使用 remote 统一表示远程端口或绑定域名
                If PType = "http" OrElse PType = "https" Then
                    If Not String.IsNullOrWhiteSpace(Draft.Domain) Then Body("remote") = Draft.Domain.Trim()
                ElseIf Draft.RemotePort > 0 Then
                    Body("remote") = Draft.RemotePort.ToString()
                End If
                Dim Req = CType(WebRequest.Create("https://api.natfrp.com/v4/tunnels"), HttpWebRequest)
                Req.Method = "POST"
                Req.Headers(HttpRequestHeader.Authorization) = Config.Token.Trim()
                Dim Json = JObject.Parse(FrpHttp(Req, Body.ToString(Formatting.None)))
                If JStr(Json, "msg", "message", "error") <> "" Then Throw New Exception("SakuraFrp 创建失败：" & JStr(Json, "msg", "message", "error"))
                Return "樱花 Frp 隧道已创建：" & Draft.Name

            Case FrpProvider.NatApp
                FrpRequireNatAppExtension()
                Dim P As New JObject From {{"token", Config.Token.Trim()}, {"name", Draft.Name},
                                           {"local_ip", Draft.LocalIp}, {"local_port", Draft.LocalPort},
                                           {"protocol", Draft.ProxyType}}
                Dim Resp = ModExt.CallExtension("com.tyw.frp.natapp", "natapp.create", P)
                Return "NatApp 隧道已创建：" & JStr(Resp, "name", "message", "msg", Draft.Name)

            Case FrpProvider.MeFrp
                If String.IsNullOrWhiteSpace(Draft.NodeId) Then Throw New Exception("请先选择 ME Frp 节点")
                Dim Body As New JObject From {
                    {"nodeId", JIntFromString(Draft.NodeId)},
                    {"proxyName", Draft.Name},
                    {"proxyType", Draft.ProxyType.ToLowerInvariant()},
                    {"localIp", If(String.IsNullOrWhiteSpace(Draft.LocalIp), "127.0.0.1", Draft.LocalIp)},
                    {"localPort", Draft.LocalPort},
                    {"remotePort", Draft.RemotePort},
                    {"domain", If(Draft.ProxyType.ToLowerInvariant() = "http" OrElse Draft.ProxyType.ToLowerInvariant() = "https",
                                  New JArray(Draft.Domain), "")},
                    {"useEncryption", Draft.Encryption},
                    {"useCompression", Draft.Compression}}
                MeFrpRequest(Config, "https://api.mefrp.com/api/auth/proxy/create", Body.ToString(Formatting.None))
                Return "ME Frp 隧道已创建：" & Draft.Name
        End Select
        Return ""
    End Function

    ''' <summary>删除隧道。</summary>
    Public Function FrpDeleteTunnel(Config As FrpSettings, Tunnel As FrpTunnelInfo) As String
        If Config Is Nothing OrElse Tunnel Is Nothing Then Throw New Exception("请先选择要删除的隧道")
        Select Case Config.Provider
            Case FrpProvider.Custom
                Dim List = FrpFetchCustom()
                List.RemoveAll(Function(t) t.Id = Tunnel.Id OrElse t.Name = Tunnel.Name)
                FrpSaveCustomTunnels(List)
                Return "已删除本地隧道：" & Tunnel.DisplayName

            Case FrpProvider.OpenFrp
                Dim Body As New JObject From {{"proxy_id", JIntFromString(Tunnel.Id)}}
                Dim Req = CType(WebRequest.Create("https://api.openfrp.net/frp/api/removeProxy"), HttpWebRequest)
                Req.Method = "POST"
                Req.Headers(HttpRequestHeader.Authorization) = Config.Token.Trim()
                Dim Json = JObject.Parse(FrpHttp(Req, Body.ToString(Formatting.None)))
                If Not JBool(Json, "flag") Then Throw New Exception("OpenFrp 删除失败：" & JStr(Json, "msg", "message"))
                Return "已删除 OpenFrp 隧道：" & Tunnel.DisplayName

            Case FrpProvider.SakuraFrp
                '樱花 v4 删除接口要求 ids 为逗号分隔的字符串
                Dim Body As New JObject From {{"ids", Tunnel.Id}}
                Dim Req = CType(WebRequest.Create("https://api.natfrp.com/v4/tunnel/delete"), HttpWebRequest)
                Req.Method = "POST"
                Req.Headers(HttpRequestHeader.Authorization) = Config.Token.Trim()
                Dim Json = JObject.Parse(FrpHttp(Req, Body.ToString(Formatting.None)))
                If JStr(Json, "msg", "message", "error") <> "" Then Throw New Exception("SakuraFrp 删除失败：" & JStr(Json, "msg", "message", "error"))
                Return "已删除樱花 Frp 隧道：" & Tunnel.DisplayName

            Case FrpProvider.ChmlFrp
                Dim Body As New JObject From {{"token", Config.Token.Trim()}, {"tunnelname", Tunnel.Name}}
                Dim Req = CType(WebRequest.Create("https://cf-v2.uapis.cn/delete_tunnel"), HttpWebRequest)
                Req.Method = "POST"
                Dim Json = JObject.Parse(FrpHttp(Req, Body.ToString(Formatting.None)))
                If JStr(Json, "state") <> "success" Then
                    Throw New Exception("CHMLFrp 官方删除接口暂不可用：" & JStr(Json, "msg", "message") & "（可到 CHMLFrp 面板删除）")
                End If
                Return "已删除 CHMLFrp 隧道：" & Tunnel.DisplayName

            Case FrpProvider.NatApp
                FrpRequireNatAppExtension()
                ModExt.CallExtension("com.tyw.frp.natapp", "natapp.delete",
                                     New JObject From {{"token", Config.Token.Trim()}, {"id", Tunnel.Id}})
                Return "已删除 NatApp 隧道：" & Tunnel.DisplayName

            Case FrpProvider.MeFrp
                Dim Body As New JObject From {{"proxyId", JIntFromString(Tunnel.Id)}}
                MeFrpRequest(Config, "https://api.mefrp.com/api/auth/proxy/delete", Body.ToString(Formatting.None))
                Return "已删除 ME Frp 隧道：" & Tunnel.DisplayName
        End Select
        Return ""
    End Function

    Private Function JIntFromString(Text As String) As Integer
        Dim V As Integer
        If Integer.TryParse(Text, V) Then Return V
        Return 0
    End Function

    '---------- 配置生成 ----------

    ''' <summary>CHMLFrp 生成官方 frpc.ini 内容，失败时返回空字符串。</summary>
    Public Function FrpChmlFrpConfig(Config As FrpSettings, Tunnel As FrpTunnelInfo) As String
        Try
            If Tunnel Is Nothing OrElse String.IsNullOrWhiteSpace(Config.Token) Then Return ""
            Dim Node = If(String.IsNullOrWhiteSpace(Config.ChmlNode), Tunnel.Node, Config.ChmlNode)
            Dim Names = If(String.IsNullOrWhiteSpace(Config.ChmlTunnelNames), Tunnel.DisplayName, Config.ChmlTunnelNames)
            If String.IsNullOrWhiteSpace(Node) Then Return ""
            Dim Url = "https://cf-v2.uapis.cn/tunnel_config?token=" & Uri.EscapeDataString(Config.Token.Trim()) &
                      "&node=" & Uri.EscapeDataString(Node) &
                      "&tunnel_names=" & Uri.EscapeDataString(Names)
            Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
            Req.Method = "GET"
            Dim Json = JObject.Parse(FrpHttp(Req))
            If JStr(Json, "state") = "success" Then Return JStr(Json, "data")
        Catch ex As Exception
            Logger.Warn(ex, "从 CHMLFrp 拉取 frpc.ini 失败，改用本地生成配置")
        End Try
        Return ""
    End Function

    ''' <summary>自定义 / CHMLFrp 回退配置：x64 用 frp 0.64 TOML，x86 用 frp 0.51 INI。</summary>
    Public Function FrpBuildIni(Config As FrpSettings, Tunnel As FrpTunnelInfo) As String
        If ArchKey = "x86" Then Return FrpBuildLegacyIni(Config, Tunnel)
        Dim Sb As New StringBuilder()
        Sb.AppendLine("[common]")
        Sb.AppendLine("serverAddr = " & ToTomlString(If(String.IsNullOrWhiteSpace(Tunnel.RemoteHost), Config.ServerAddress, Tunnel.RemoteHost)))
        If Config.ServerPort > 0 Then Sb.AppendLine("serverPort = " & Config.ServerPort)
        If Not String.IsNullOrWhiteSpace(Config.User) Then Sb.AppendLine("user = " & ToTomlString(Config.User))
        If Not String.IsNullOrWhiteSpace(Config.Token) AndAlso Config.Provider = FrpProvider.Custom Then
            Sb.AppendLine("auth.token = " & ToTomlString(Config.Token))
        End If
        Sb.AppendLine()
        Dim Name = If(String.IsNullOrWhiteSpace(Tunnel.Name), "minecraft", Tunnel.Name)
        Sb.AppendLine("[[proxies]]")
        Sb.AppendLine("name = " & ToTomlString(Name))
        Sb.AppendLine("type = " & ToTomlString(If(String.IsNullOrWhiteSpace(Tunnel.ProxyType), "tcp", Tunnel.ProxyType.ToLowerInvariant())))
        Sb.AppendLine("localIP = " & ToTomlString(If(String.IsNullOrWhiteSpace(Tunnel.LocalIp), "127.0.0.1", Tunnel.LocalIp)))
        Sb.AppendLine("localPort = " & Tunnel.LocalPort)
        If {"tcp", "udp"}.Contains(Tunnel.ProxyType.ToLowerInvariant()) AndAlso Tunnel.RemotePort > 0 Then
            Sb.AppendLine("remotePort = " & Tunnel.RemotePort)
        End If
        Return Sb.ToString()
    End Function

    Private Function FrpBuildLegacyIni(Config As FrpSettings, Tunnel As FrpTunnelInfo) As String
        Dim Sb As New StringBuilder()
        Sb.AppendLine("[common]")
        Sb.AppendLine("server_addr = " & If(String.IsNullOrWhiteSpace(Tunnel.RemoteHost), Config.ServerAddress, Tunnel.RemoteHost))
        If Config.ServerPort > 0 Then Sb.AppendLine("server_port = " & Config.ServerPort)
        If Not String.IsNullOrWhiteSpace(Config.User) Then Sb.AppendLine("user = " & Config.User)
        If Not String.IsNullOrWhiteSpace(Config.Token) AndAlso Config.Provider = FrpProvider.Custom Then Sb.AppendLine("token = " & Config.Token)
        Sb.AppendLine()
        Dim Name = If(String.IsNullOrWhiteSpace(Tunnel.Name), "minecraft", Tunnel.Name)
        Sb.AppendLine("[" & Name & "]")
        Sb.AppendLine("type = " & If(String.IsNullOrWhiteSpace(Tunnel.ProxyType), "tcp", Tunnel.ProxyType.ToLowerInvariant()))
        Sb.AppendLine("local_ip = " & If(String.IsNullOrWhiteSpace(Tunnel.LocalIp), "127.0.0.1", Tunnel.LocalIp))
        Sb.AppendLine("local_port = " & Tunnel.LocalPort)
        If Tunnel.ProxyType.ToLowerInvariant() = "tcp" OrElse Tunnel.ProxyType.ToLowerInvariant() = "udp" Then
            Sb.AppendLine("remote_port = " & Tunnel.RemotePort)
        End If
        Return Sb.ToString()
    End Function

    Private Function ToTomlString(Text As String) As String
        Dim Q As String = ChrW(34)
        Dim S As String = If(Text, "")
        S = S.Replace("\", "\\")
        S = S.Replace(Q, "\" & Q)
        Return Q & S & Q
    End Function

    ''' <summary>运行中的 frpc 进程与日志。</summary>
    Public Class FrpSession
        Public Property Process As Process = Nothing
        Public Property Log As String = ""
        Public Property TargetAddress As String = ""
        Public Property Provider As FrpProvider = FrpProvider.Custom
        Public Property StartedAt As DateTime = DateTime.MinValue

        Public ReadOnly Property IsRunning As Boolean
            Get
                Try
                    Return Process IsNot Nothing AndAlso Not Process.HasExited
                Catch
                    Return False
                End Try
            End Get
        End Property
    End Class

    Public FrpCurrentSession As FrpSession = Nothing

    ''' <summary>启动 FRP 隧道，自动按需下载客户端，返回会话对象。</summary>
    Public Function FrpStart(Config As FrpSettings, Tunnel As FrpTunnelInfo) As FrpSession
        If Config Is Nothing Then Throw New Exception("FRP 配置为空")
        If Tunnel Is Nothing Then Throw New Exception("请先选择一条隧道")
        If Config.Provider = FrpProvider.NatApp Then Return FrpStartNatApp(Config, Tunnel)

        Dim Exe = FrpEnsureFrpc(Config.Provider, Config.Token)
        DirectoryUtils.Create(WorkFolder)
        Dim Args As String = ""
        Dim ConfigPath As String = ""
        Dim WorkDir As String = IO.Path.GetDirectoryName(Exe)
        Dim LegacyIni = ArchKey = "x86"

        Select Case Config.Provider
            Case FrpProvider.OpenFrp
                Args = "-u " & FrpQuote(Config.Token.Trim()) & " -p " & FrpQuote(Tunnel.Id)
            Case FrpProvider.SakuraFrp
                Args = "-f " & FrpQuote(Tunnel.Id)
            Case FrpProvider.MeFrp
                Dim Ini = FrpMeFrpConfig(Config, Tunnel, LegacyIni)
                If String.IsNullOrWhiteSpace(Ini) Then Ini = FrpBuildIni(Config, Tunnel)
                ConfigPath = FrpTunnelConfigPath(Config.Provider, Tunnel, LegacyIni OrElse Ini.Contains("server_addr"))
                DirectoryUtils.Create(IO.Path.GetDirectoryName(ConfigPath))
                FileUtils.Write(ConfigPath, Ini)
                Args = "-c " & FrpQuote(ConfigPath)
                WorkDir = IO.Path.GetDirectoryName(ConfigPath)
            Case FrpProvider.ChmlFrp
                Dim Ini = FrpChmlFrpConfig(Config, Tunnel)
                If String.IsNullOrWhiteSpace(Ini) Then Ini = FrpBuildIni(Config, Tunnel)
                ConfigPath = FrpTunnelConfigPath(Config.Provider, Tunnel, Ini.Contains("server_addr"))
                DirectoryUtils.Create(IO.Path.GetDirectoryName(ConfigPath))
                FileUtils.Write(ConfigPath, Ini)
                Args = "-c " & FrpQuote(ConfigPath)
                WorkDir = IO.Path.GetDirectoryName(ConfigPath)
            Case Else
                Dim Ini = FrpBuildIni(Config, Tunnel)
                ConfigPath = FrpTunnelConfigPath(Config.Provider, Tunnel, LegacyIni)
                DirectoryUtils.Create(IO.Path.GetDirectoryName(ConfigPath))
                FileUtils.Write(ConfigPath, Ini)
                Args = "-c " & FrpQuote(ConfigPath)
                WorkDir = IO.Path.GetDirectoryName(ConfigPath)
        End Select

        Dim Info As New ProcessStartInfo With {
            .FileName = Exe,
            .Arguments = Args,
            .WorkingDirectory = If(String.IsNullOrEmpty(WorkDir), WorkFolder, WorkDir),
            .UseShellExecute = False,
            .CreateNoWindow = True,
            .RedirectStandardOutput = True,
            .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8,
            .StandardErrorEncoding = Encoding.UTF8
        }
        If Config.Provider = FrpProvider.SakuraFrp Then
            Info.EnvironmentVariables("NATFRP_TOKEN") = Config.Token.Trim()
        End If

        Dim Proc As New Process With {.StartInfo = Info, .EnableRaisingEvents = True}
        Dim Session As New FrpSession With {
            .Process = Proc,
            .Provider = Config.Provider,
            .TargetAddress = Tunnel.Address,
            .StartedAt = DateTime.Now,
            .Log = $"启动：{IO.Path.GetFileName(Exe)} {Args}" & vbCrLf
        }
        Dim LogLock As New Object()
        AddHandler Proc.OutputDataReceived, Sub(sender As Object, e As DataReceivedEventArgs)
                                                If e.Data Is Nothing Then Return
                                                SyncLock LogLock
                                                    Session.Log &= e.Data & vbCrLf
                                                    If Session.Log.Length > 40000 Then Session.Log = Session.Log.Substring(Session.Log.Length - 40000)
                                                End SyncLock
                                            End Sub
        AddHandler Proc.ErrorDataReceived, Sub(sender As Object, e As DataReceivedEventArgs)
                                               If e.Data Is Nothing Then Return
                                               SyncLock LogLock
                                                   Session.Log &= e.Data & vbCrLf
                                                   If Session.Log.Length > 40000 Then Session.Log = Session.Log.Substring(Session.Log.Length - 40000)
                                               End SyncLock
                                           End Sub
        Try
            If Not Proc.Start() Then Throw New Exception("无法启动客户端程序")
            Proc.BeginOutputReadLine()
            Proc.BeginErrorReadLine()
        Catch ex As Exception
            Try : Proc.Dispose() : Catch : End Try
            Throw New Exception("启动 FRP 失败：" & ex.Message)
        End Try
        FrpCurrentSession = Session
        Return Session
    End Function

    ''' <summary>NatApp 完全由闭源拓展启动并管理客户端进程，启动器只附加监控返回的 PID。</summary>
    Private Function FrpStartNatApp(Config As FrpSettings, Tunnel As FrpTunnelInfo) As FrpSession
        FrpRequireNatAppExtension()
        Dim Auth = If(Not String.IsNullOrWhiteSpace(Tunnel.Id), Tunnel.Id, Config.Token.Trim())
        If String.IsNullOrWhiteSpace(Auth) Then Throw New Exception("请先填写 NatApp 隧道的 authtoken")
        Dim Body As New JObject From {
            {"token", Config.Token.Trim()},
            {"authtoken", Auth},
            {"id", Auth},
            {"name", Tunnel.DisplayName},
            {"local_ip", If(String.IsNullOrWhiteSpace(Tunnel.LocalIp), "127.0.0.1", Tunnel.LocalIp)},
            {"local_port", If(Tunnel.LocalPort > 0, Tunnel.LocalPort, 25565)}}
        Dim Resp = ModExt.CallExtension("com.tyw.frp.natapp", "natapp.start", Body)
        Dim Pid = 0
        If Resp IsNot Nothing Then Integer.TryParse(JStr(Resp, "pid", "processId"), Pid)
        If Pid <= 0 Then Throw New Exception("NatApp 拓展未返回客户端进程 PID，请确认拓展已启用且版本支持 natapp.start")
        Dim Proc As Process
        Try
            Proc = Process.GetProcessById(Pid)
        Catch ex As Exception
            Throw New Exception("NatApp 客户端进程已退出或无法附加监控：" & ex.Message)
        End Try
        Dim Session As New FrpSession With {
            .Process = Proc,
            .Provider = FrpProvider.NatApp,
            .TargetAddress = Tunnel.Address,
            .StartedAt = DateTime.Now,
            .Log = $"由闭源拓展 com.tyw.frp.natapp 启动，进程 PID {Pid}" & vbCrLf
        }
        FrpCurrentSession = Session
        Return Session
    End Function

    ''' <summary>停止当前 FRP 隧道（含子进程）。</summary>
    Public Sub FrpStop(Session As FrpSession)
        If Session Is Nothing Then Return
        Dim Proc = Session.Process
        If Proc Is Nothing Then Return
        Try
            If Not Proc.HasExited Then
                Dim KillInfo As New ProcessStartInfo("taskkill", "/T /F /PID " & Proc.Id) With {
                    .UseShellExecute = False,
                    .CreateNoWindow = True
                }
                Using P = Process.Start(KillInfo)
                    P.WaitForExit(3000)
                End Using
                If Not Proc.HasExited Then Proc.Kill()
            End If
        Catch ex As Exception
            Logger.Warn(ex, "结束 FRP 进程失败")
            Try : Proc.Kill() : Catch : End Try
        Finally
            Try : Proc.Dispose() : Catch : End Try
        End Try
        If FrpCurrentSession Is Session Then FrpCurrentSession = Nothing
    End Sub

    '---------- 联机拓展联网加载（以后所有联机拓展都走这套目录） ----------

    ''' <summary>从服务端目录下载并安装一个联机拓展（闭源 .tmlext 包）。</summary>
    Public Function FrpInstallLinkExtension(ExtId As String, Optional LoaderToSyncProgress As LoaderBase = Nothing) As String
        Dim Cat = FrpLoadCatalog(True)
        Dim Item = Cat.Extensions.FirstOrDefault(Function(x) x.Id.Equals(ExtId, StringComparison.OrdinalIgnoreCase))
        Dim Url = If(Item IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Item.Url),
                     Item.Url,
                     FrpServerBase & "FRP/extensions/" & ExtId & ".tmlext")
        'ModExt.Install 按文件扩展名识别包类型，临时文件必须保留 .tmlext / .jar 后缀
        Dim Ext As String = ".tmlext"
        Try
            Dim Cand = Path.GetExtension(New Uri(Url).AbsolutePath).ToLowerInvariant()
            If Cand = ".tmlext" OrElse Cand = ".jar" Then Ext = Cand
        Catch
        End Try
        Dim Temp = Paths.AppDataThenName & "FRP\" & ExtId & Ext
        DirectoryUtils.Create(Paths.AppDataThenName & "FRP\")
        If File.Exists(Temp) Then
            Try
                File.Delete(Temp)
            Catch
            End Try
        End If
        Try
            NetDownloadByLoader(Url, Temp, LoaderToSyncProgress)
            If LoaderToSyncProgress IsNot Nothing Then LoaderToSyncProgress.Progress = 0.9
            ModExt.Init()
            ModExt.Scan()
            Dim Installed = ModExt.Install(Temp)
            If Installed Is Nothing Then Throw New Exception("拓展安装失败：" & ExtId)
            If Installed.State = ExtState.Error Then Throw New Exception("拓展校验失败：" & Installed.ErrorMessage)
            If Not ModExt.Enable(Installed.Id, True) Then Throw New Exception("拓展启用失败：" & Installed.ErrorMessage)
            If LoaderToSyncProgress IsNot Nothing Then LoaderToSyncProgress.Progress = 1
            Return Installed.Name & " " & Installed.Version
        Finally
            Try
                If File.Exists(Temp) Then File.Delete(Temp)
            Catch
            End Try
        End Try
    End Function

    ''' <summary>服务端分发的联机拓展目录（后续新增服务商只需改服务端 catalog.json）。</summary>
    Public Function FrpOnlineLinkExtensions() As List(Of FrpCatalogExtension)
        Return FrpLoadCatalog().Extensions
    End Function

    Private Function FrpQuote(Text As String) As String
        If Text Is Nothing Then Return ""
        Dim Q As String = ChrW(34)
        If Text.Contains(" ") OrElse Text.Contains(Q) Then Return Q & Text.Replace(Q, Q & Q) & Q
        Return Text
    End Function

End Module
