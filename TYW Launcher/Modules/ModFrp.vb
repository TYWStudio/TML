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
End Enum

''' <summary>一条 FRP 隧道的信息（统一自各服务商 API 或本地自定义配置）。</summary>
Public Class FrpTunnelInfo
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public Property Node As String = ""
    Public Property ProxyType As String = "tcp"
    Public Property LocalIp As String = "127.0.0.1"
    Public Property LocalPort As Integer = 25565
    Public Property RemoteHost As String = ""
    Public Property RemotePort As Integer = 0
    Public Property Online As Boolean = False
    Public Property Enabled As Boolean = True
    Public Property Raw As JToken = Nothing

    ''' <summary>可直接分享给朋友的公网连接地址。</summary>
    Public ReadOnly Property Address As String
        Get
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

''' <summary>FRP 配置，持久化到启动器数据目录的 FrpSettings.json。</summary>
Public Class FrpSettings
    Public Property Provider As FrpProvider = FrpProvider.Custom
    Public Property Token As String = ""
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
End Class

''' <summary>
''' FRP 内网穿透管理：支持自定义 frpc、CHMLFrp、OpenFrp、樱花 Frp（SakuraFrp）。
''' 三家服务商通过各自开放 API 拉取隧道列表，使用服务商专用 frpc 启动；
''' 自定义模式由启动器生成 frpc.ini 并调用用户指定的 frpc.exe。
''' </summary>
Public Module ModFrp

    Private ReadOnly Property SettingsPath As String
        Get
            Return Paths.AppDataThenName & "FrpSettings.json"
        End Get
    End Property

    Private ReadOnly Property WorkFolder As String
        Get
            Return Paths.AppDataThenName & "FRP\"
        End Get
    End Property

    Public Function FrpLoadSettings() As FrpSettings
        Try
            If Not FileUtils.Exists(SettingsPath) Then Return New FrpSettings()
            Dim Raw = FileUtils.ReadAsString(SettingsPath)
            If String.IsNullOrWhiteSpace(Raw) Then Return New FrpSettings()
            Dim Data = JsonConvert.DeserializeObject(Of FrpSettings)(Raw)
            If Data Is Nothing Then Return New FrpSettings()
            Return Data
        Catch ex As Exception
            Logger.Warn(ex, "读取 FRP 配置失败，使用默认配置")
            Return New FrpSettings()
        End Try
    End Function

    Public Sub FrpSaveSettings(Config As FrpSettings)
        If Config Is Nothing Then Return
        Try
            DirectoryUtils.Create(Paths.AppDataThenName)
            FileUtils.Write(SettingsPath, JsonConvert.SerializeObject(Config, Formatting.Indented))
        Catch ex As Exception
            Logger.Warn(ex, "保存 FRP 配置失败")
        End Try
    End Sub

    Public Function FrpProviderName(Provider As FrpProvider) As String
        Select Case Provider
            Case FrpProvider.ChmlFrp : Return "CHMLFrp"
            Case FrpProvider.OpenFrp : Return "OpenFrp"
            Case FrpProvider.SakuraFrp : Return "樱花 Frp"
            Case Else : Return "自定义 FRP"
        End Select
    End Function

    ''' <summary>frpc 可执行文件的推荐存放目录（可由用户自行选择覆盖）。</summary>
    Public Function FrpDefaultFrpcPath(Provider As FrpProvider) As String
        Select Case Provider
            Case FrpProvider.ChmlFrp : Return WorkFolder & "chmlfrp\frpc.exe"
            Case FrpProvider.OpenFrp : Return WorkFolder & "openfrp\frpc.exe"
            Case FrpProvider.SakuraFrp : Return WorkFolder & "sakurafrp\frpc.exe"
            Case Else : Return WorkFolder & "custom\frpc.exe"
        End Select
    End Function

    '---------- HTTP 辅助 ----------

    Private Function FrpHttp(Request As HttpWebRequest, Optional Body As String = "") As String
        Request.Timeout = 15000
        Request.ReadWriteTimeout = 15000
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
        Using Response = CType(Request.GetResponse(), HttpWebResponse)
            Using Reader As New StreamReader(Response.GetStream(), Encoding.UTF8)
                Return Reader.ReadToEnd()
            End Using
        End Using
    End Function

    Private Function JStr(Token As JToken, ParamArray Keys As String()) As String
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

    ''' <summary>拉取当前服务商的隧道列表；自定义模式返回由本地配置构造的一条隧道。</summary>
    Public Function FrpFetchTunnels(Config As FrpSettings) As List(Of FrpTunnelInfo)
        If Config Is Nothing Then Config = New FrpSettings()
        Dim Result As New List(Of FrpTunnelInfo)()
        Select Case Config.Provider
            Case FrpProvider.Custom
                Result.Add(New FrpTunnelInfo With {
                    .Id = Config.TunnelName,
                    .Name = Config.TunnelName,
                    .Node = Config.ServerAddress,
                    .ProxyType = If(String.IsNullOrWhiteSpace(Config.ProxyType), "tcp", Config.ProxyType.ToLowerInvariant()),
                    .LocalIp = If(String.IsNullOrWhiteSpace(Config.LocalIp), "127.0.0.1", Config.LocalIp),
                    .LocalPort = Config.LocalPort,
                    .RemoteHost = Config.ServerAddress,
                    .RemotePort = Config.RemotePort,
                    .Online = True,
                    .Enabled = True})
                Return Result

            Case FrpProvider.ChmlFrp
                'CHMLFrp V2 API：https://cf-v2.uapis.cn/tunnel?token=xxx
                If String.IsNullOrWhiteSpace(Config.Token) Then Throw New Exception("请先填写 CHMLFrp 用户令牌（Token）")
                Dim Url = "https://cf-v2.uapis.cn/tunnel?token=" & Uri.EscapeDataString(Config.Token.Trim())
                Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
                Req.Method = "GET"
                Dim Json = JObject.Parse(FrpHttp(Req))
                If JStr(Json, "state") <> "success" Then Throw New Exception("CHMLFrp 返回错误：" & JStr(Json, "msg", "message"))
                Dim Data = Json("data")
                If Data IsNot Nothing AndAlso Data.Type = JTokenType.Array Then
                    For Each Item In CType(Data, JArray)
                        Dim Host = JStr(Item, "ip")
                        Dim Remote = JStr(Item, "dorp")
                        Result.Add(New FrpTunnelInfo With {
                            .Id = JStr(Item, "id", "name"),
                            .Name = JStr(Item, "name"),
                            .Node = JStr(Item, "node"),
                            .ProxyType = JStr(Item, "type"),
                            .LocalIp = JStr(Item, "localip", "local_ip"),
                            .LocalPort = JInt(Item, "nport", "local_port"),
                            .RemoteHost = Host,
                            .RemotePort = JInt(Item, "dorp", "remote_port"),
                            .Online = JBool(Item, "state", "online"),
                            .Enabled = True,
                            .Raw = Item})
                    Next
                End If
                Return Result

            Case FrpProvider.OpenFrp
                'OpenFrp OPENAPI：POST https://api.openfrp.net/frp/api/getUserProxies，Authorization 头为用户访问密钥
                If String.IsNullOrWhiteSpace(Config.Token) Then Throw New Exception("请先填写 OpenFrp 访问密钥（Token）")
                Dim Req = CType(WebRequest.Create("https://api.openfrp.net/frp/api/getUserProxies"), HttpWebRequest)
                Req.Method = "POST"
                Req.Headers(HttpRequestHeader.Authorization) = Config.Token.Trim()
                Dim Json = JObject.Parse(FrpHttp(Req, "{}"))
                If Not JBool(Json, "flag") Then Throw New Exception("OpenFrp 返回错误：" & JStr(Json, "msg", "message"))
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

            Case FrpProvider.SakuraFrp
                '樱花 Frp：优先使用 v4 API，失败时回退 v3 接口
                If String.IsNullOrWhiteSpace(Config.Token) Then Throw New Exception("请先填写 SakuraFrp 访问密钥（Access Token）")
                Dim Token = Config.Token.Trim()
                Dim Json As JObject = Nothing
                Dim LastErr As Exception = Nothing
                For Each Url In {"https://api.natfrp.com/v4/tunnels", "https://api.natfrp.com/user/tunnels"}
                    Try
                        Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
                        Req.Method = "GET"
                        Req.Headers(HttpRequestHeader.Authorization) = Token
                        Json = JObject.Parse(FrpHttp(Req))
                        If Json IsNot Nothing Then Exit For
                    Catch ex As Exception
                        LastErr = ex
                    End Try
                Next
                If Json Is Nothing Then Throw New Exception("连接 SakuraFrp API 失败：" & If(LastErr IsNot Nothing, LastErr.Message, "未知错误"))
                If JStr(Json, "error") <> "" Then Throw New Exception("SakuraFrp 返回错误：" & JStr(Json, "error", "msg", "message"))
                Dim Data = Json("data")
                If Data IsNot Nothing AndAlso Data.Type = JTokenType.Object AndAlso Data("list") IsNot Nothing Then Data = Data("list")
                If Data IsNot Nothing AndAlso Data.Type = JTokenType.Array Then
                    For Each Item In CType(Data, JArray)
                        Result.Add(New FrpTunnelInfo With {
                            .Id = JStr(Item, "id"),
                            .Name = JStr(Item, "name"),
                            .Node = JStr(Item, "node", "node_name"),
                            .ProxyType = JStr(Item, "type"),
                            .LocalIp = JStr(Item, "local_ip", "localIp"),
                            .LocalPort = JInt(Item, "local_port", "localPort"),
                            .RemoteHost = JStr(Item, "remote_ip", "remoteIp", "remote_host"),
                            .RemotePort = JInt(Item, "remote_port", "remotePort"),
                            .Online = JBool(Item, "online", "status"),
                            .Enabled = True,
                            .Raw = Item})
                    Next
                End If
                Return Result
        End Select
        Return Result
    End Function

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

    ''' <summary>为自定义模式或 CHMLFrp 回退生成 frpc.ini 内容。</summary>
    Public Function FrpBuildIni(Config As FrpSettings, Tunnel As FrpTunnelInfo) As String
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

    ''' <summary>解析 frpc 可执行文件路径：优先用户配置，其次自动探测推荐目录与启动器目录。</summary>
    Public Function FrpResolveFrpc(Config As FrpSettings) As String
        If Config IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Config.FrpcPath) Then
            Dim Custom = Config.FrpcPath.Trim().Trim(""""c)
            If IO.File.Exists(Custom) Then Return Custom
        End If
        Dim Candidates As New List(Of String)
        If Config IsNot Nothing Then Candidates.Add(FrpDefaultFrpcPath(Config.Provider))
        Candidates.Add(WorkFolder & "frpc.exe")
        Candidates.Add(IO.Path.GetDirectoryName(PathExe) & "\frpc.exe")
        For Each Item In Candidates
            If IO.File.Exists(Item) Then Return Item
        Next
        Return ""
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

    ''' <summary>启动 FRP 隧道，返回会话对象（进程异常或缺少 frpc 时抛出异常）。</summary>
    Public Function FrpStart(Config As FrpSettings, Tunnel As FrpTunnelInfo) As FrpSession
        If Config Is Nothing Then Throw New Exception("FRP 配置为空")
        If Tunnel Is Nothing Then Throw New Exception("请先选择一条隧道")

        Dim Frpc = FrpResolveFrpc(Config)
        If Frpc = "" Then
            Throw New Exception("未找到 frpc.exe。" & vbCrLf &
                                "请在上方「frpc 程序路径」选择对应服务商发行的 frpc 可执行文件：" & vbCrLf &
                                "· CHMLFrp / OpenFrp / 樱花 Frp 需要各自官网下载的服务商专用 frpc；" & vbCrLf &
                                "· 自定义 FRP 可使用官方 frp 的 frpc.exe。")
        End If

        DirectoryUtils.Create(WorkFolder)
        Dim Args As String = ""
        Dim IniPath As String = ""
        Dim WorkDir As String = IO.Path.GetDirectoryName(Frpc)

        Select Case Config.Provider
            Case FrpProvider.OpenFrp
                Args = "-u " & FrpQuote(Config.Token.Trim()) & " -p " & FrpQuote(Tunnel.Id)
            Case FrpProvider.SakuraFrp
                Args = "-f " & FrpQuote(Tunnel.Id)
            Case FrpProvider.ChmlFrp
                Dim Ini = FrpChmlFrpConfig(Config, Tunnel)
                If String.IsNullOrWhiteSpace(Ini) Then Ini = FrpBuildIni(Config, Tunnel)
                IniPath = WorkFolder & "chmlfrp.ini"
                FileUtils.Write(IniPath, Ini)
                Args = "-c " & FrpQuote(IniPath)
                WorkDir = WorkFolder
            Case Else
                Dim Ini = FrpBuildIni(Config, Tunnel)
                IniPath = WorkFolder & "custom.ini"
                FileUtils.Write(IniPath, Ini)
                Args = "-c " & FrpQuote(IniPath)
                WorkDir = WorkFolder
        End Select

        Dim Info As New ProcessStartInfo With {
            .FileName = Frpc,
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
            .Log = $"启动：{IO.Path.GetFileName(Frpc)} {Args}" & vbCrLf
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
            If Not Proc.Start() Then Throw New Exception("无法启动 frpc.exe")
            Proc.BeginOutputReadLine()
            Proc.BeginErrorReadLine()
        Catch ex As Exception
            Try : Proc.Dispose() : Catch : End Try
            Throw New Exception("启动 frpc 失败：" & ex.Message)
        End Try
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
                'frpc 可能派生子进程，用 taskkill 结束整棵进程树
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

    Private Function FrpQuote(Text As String) As String
        If Text Is Nothing Then Return ""
        Dim Q = ChrW(34)
        If Text.Contains(" ") OrElse Text.Contains(Q) Then Return Q & Text.Replace(Q, Q & Q) & Q
        Return Text
    End Function

End Module
