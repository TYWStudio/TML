Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Security.Cryptography
Imports System.Text
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>服务端 VoxLink 分发目录中的一项（CLI / GUI）。</summary>
Public Class VoxLinkAsset
    Public Property Url As String = ""
    Public Property Official As String = ""
    Public Property Sha256 As String = ""
    Public Property Size As Long = 0
End Class

''' <summary>VoxLink 服务端版本目录（VoxLink/catalog.json）。</summary>
Public Class VoxLinkCatalog
    Public Property Version As String = "1.0.5"
    Public Property ProtocolVersion As Integer = 7
    Public Property Cli As VoxLinkAsset = New VoxLinkAsset()
    Public Property Ui As VoxLinkAsset = New VoxLinkAsset()
End Class

''' <summary>VoxLink 当前房间会话状态（由 CLI 的 ndjson 事件流驱动）。</summary>
Public Class VoxLinkSessionState
    Public Property Running As Boolean = False
    Public Property RoomCode As String = ""
    Public Property RoomName As String = ""
    Public Property IsHost As Boolean = False
    Public Property Phase As String = ""
    Public Property Status As String = ""
    Public Property Address As String = ""
    Public Property Detail As String = ""
    Public Property Logs As New List(Of String)()

    Public Sub AppendLog(Line As String)
        If String.IsNullOrWhiteSpace(Line) Then Return
        Logs.Add(Line.Trim())
        While Logs.Count > 40
            Logs.RemoveAt(0)
        End While
    End Sub
End Class

''' <summary>
''' VoxLink 联机内核管理：与陶瓦联机一样，打开页面不下载，首次点击启动/建房/加房时自动下载官方 CLI，
''' 校验 SHA-256 后通过官方 ndjson 协议创建或加入房间。客户端由 TYW 服务端优先分发，官方源兜底。
''' </summary>
Module ModVoxLink

    Private Const DefaultVersion As String = "1.0.5"
    Private Const DefaultCliUrl As String = "https://github.com/AUGUHDAR/VoxLink-app/releases/download/1.0.5/VoxLink-CLI-windows-amd64-v1.0.5.exe"
    Private Const DefaultCliSha256 As String = "58c0cd014854c2b05e56611ae8e814fa0f3768d0cdfa145c7adbbff937026fb8"
    Private Const DefaultUiUrl As String = "https://github.com/AUGUHDAR/VoxLink-app/releases/download/1.0.5/VoxLink-UI-windows-amd64-v1.0.5.exe"
    Private Const DefaultUiSha256 As String = "6f87da3790695f75285bbba336d436991dbe4f386bfb79ff650086fc66936699"

    Private CachedCatalog As VoxLinkCatalog = Nothing
    Private CurrentProcess As Process = Nothing

    Private ReadOnly Property WorkFolder As String
        Get
            Return Paths.AppDataThenName & "VoxLink\"
        End Get
    End Property

    Private ReadOnly Property CatalogCachePath As String
        Get
            Return WorkFolder & "catalog.json"
        End Get
    End Property

    Public ReadOnly Property CliPath As String
        Get
            Return WorkFolder & "VoxLink-CLI-windows-amd64.exe"
        End Get
    End Property

    Public ReadOnly Property UiPath As String
        Get
            Return WorkFolder & "VoxLink-UI-windows-amd64.exe"
        End Get
    End Property

    Public ReadOnly Property VoxLinkServerBase As String
        Get
            Dim S = ModSecret.ServerAddress
            If String.IsNullOrWhiteSpace(S) Then Return ""
            If Not S.EndsWith("/") Then S &= "/"
            Return S
        End Get
    End Property

    Public Function VoxLinkIsCliReady() As Boolean
        Return File.Exists(CliPath) AndAlso New FileInfo(CliPath).Length > 1000000
    End Function

    Private Function VoxSha256(FilePath As String) As String
        Using Sha = SHA256.Create()
            Using Stream = File.OpenRead(FilePath)
                Return BitConverter.ToString(Sha.ComputeHash(Stream)).Replace("-", "").ToLowerInvariant()
            End Using
        End Using
    End Function

    Private Function VoxHttpGet(Url As String) As String
        Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
        Req.Method = "GET"
        Req.Timeout = 15000
        Req.ReadWriteTimeout = 15000
        Req.UserAgent = $"TYWLauncher/{VersionBaseName}"
        Req.Accept = "application/json, text/plain, */*"
        Req.Headers(HttpRequestHeader.CacheControl) = "no-cache"
        Using Resp = CType(Req.GetResponse(), HttpWebResponse)
            Using Reader As New StreamReader(Resp.GetResponseStream(), Encoding.UTF8)
                Return Reader.ReadToEnd()
            End Using
        End Using
    End Function

    ''' <summary>读取服务端 VoxLink/catalog.json，失败时使用本地缓存或内置官方版本信息。</summary>
    Public Function VoxLoadCatalog(Optional Force As Boolean = False) As VoxLinkCatalog
        If Not Force AndAlso CachedCatalog IsNot Nothing Then Return CachedCatalog
        Dim Base = VoxLinkServerBase
        If Not String.IsNullOrWhiteSpace(Base) Then
            Try
                Dim Json = JObject.Parse(VoxHttpGet(Base & "VoxLink/catalog.json"))
                Dim Cat As New VoxLinkCatalog With {
                    .Version = JStr(Json, "version"),
                    .ProtocolVersion = If(Json("protocolVersion") IsNot Nothing, CInt(Json("protocolVersion")), 7),
                    .Cli = VoxParseAsset(Json("cli")),
                    .Ui = VoxParseAsset(Json("ui"))
                }
                DirectoryUtils.Create(WorkFolder)
                FileUtils.Write(CatalogCachePath, Json.ToString())
                CachedCatalog = Cat
                Return Cat
            Catch ex As Exception
                Logger.Warn(ex, "读取服务端 VoxLink 目录失败，尝试本地缓存")
            End Try
        End If
        Try
            If File.Exists(CatalogCachePath) Then
                Dim Json = JObject.Parse(FileUtils.ReadAsString(CatalogCachePath))
                CachedCatalog = New VoxLinkCatalog With {
                    .Version = JStr(Json, "version"),
                    .ProtocolVersion = If(Json("protocolVersion") IsNot Nothing, CInt(Json("protocolVersion")), 7),
                    .Cli = VoxParseAsset(Json("cli")),
                    .Ui = VoxParseAsset(Json("ui"))
                }
                Return CachedCatalog
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取 VoxLink 本地目录缓存失败")
        End Try
        CachedCatalog = VoxBuiltInCatalog()
        Return CachedCatalog
    End Function

    Private Function VoxBuiltInCatalog() As VoxLinkCatalog
        Return New VoxLinkCatalog With {
            .Version = DefaultVersion,
            .ProtocolVersion = 7,
            .Cli = New VoxLinkAsset With {.Url = DefaultCliUrl, .Official = DefaultCliUrl, .Sha256 = DefaultCliSha256},
            .Ui = New VoxLinkAsset With {.Url = DefaultUiUrl, .Official = DefaultUiUrl, .Sha256 = DefaultUiSha256}
        }
    End Function

    Private Function VoxParseAsset(Token As JToken) As VoxLinkAsset
        Dim A As New VoxLinkAsset()
        If TypeOf Token IsNot JObject Then Return A
        A.Url = JStr(Token, "url")
        A.Official = JStr(Token, "official")
        A.Sha256 = JStr(Token, "sha256").ToLowerInvariant()
        If Token("size") IsNot Nothing Then
            Try
                A.Size = CLng(Token("size"))
            Catch
            End Try
        End If
        Return A
    End Function

    Private Function VoxResolveUrl(RelativeOrAbsolute As String) As String
        If String.IsNullOrWhiteSpace(RelativeOrAbsolute) Then Return ""
        If RelativeOrAbsolute.StartsWith("http://", StringComparison.OrdinalIgnoreCase) OrElse
           RelativeOrAbsolute.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then
            Return RelativeOrAbsolute
        End If
        Dim Base = VoxLinkServerBase
        If String.IsNullOrWhiteSpace(Base) Then Return ""
        Return Base & "VoxLink/" & RelativeOrAbsolute.TrimStart("/"c)
    End Function

    ''' <summary>首次使用时自动下载并校验 VoxLink 官方 CLI，无需用户手动选择文件。</summary>
    Public Function VoxEnsureCli(Optional Force As Boolean = False) As String
        Return VoxEnsureAsset(False, Force)
    End Function

    Public Function VoxEnsureUi() As String
        Return VoxEnsureAsset(True, False)
    End Function

    Private Function VoxEnsureAsset(IsUi As Boolean, Force As Boolean) As String
        Dim Target = If(IsUi, UiPath, CliPath)
        Dim Name = If(IsUi, "VoxLink 图形界面", "VoxLink CLI 内核")
        DirectoryUtils.Create(WorkFolder)
        Dim Cat = VoxLoadCatalog()
        Dim Asset = If(IsUi, Cat.Ui, Cat.Cli)
        Dim ExpectedSha = If(Not String.IsNullOrWhiteSpace(Asset.Sha256), Asset.Sha256,
                             If(IsUi, DefaultUiSha256, DefaultCliSha256))
        Dim FallbackUrl = If(IsUi, DefaultUiUrl, DefaultCliUrl)

        If Not Force AndAlso File.Exists(Target) Then
            If New FileInfo(Target).Length > 1000000 AndAlso
               (String.IsNullOrWhiteSpace(ExpectedSha) OrElse VoxSha256(Target) = ExpectedSha) Then
                Return Target
            End If
            Try
                File.Delete(Target)
            Catch
            End Try
        End If

        Dim Urls As New List(Of String)()
        Dim ServerUrl = VoxResolveUrl(Asset.Url)
        If Not String.IsNullOrWhiteSpace(ServerUrl) AndAlso Not Urls.Contains(ServerUrl) Then Urls.Add(ServerUrl)
        If Not String.IsNullOrWhiteSpace(Asset.Official) AndAlso Not Urls.Contains(Asset.Official) Then Urls.Add(Asset.Official)
        If Not Urls.Contains(FallbackUrl) Then Urls.Add(FallbackUrl)

        Dim Temp = Target & ".downloading"
        Dim LastErr As Exception = Nothing
        For Each Url In Urls
            Try
                If File.Exists(Temp) Then File.Delete(Temp)
                NetDownloadByLoader(Url, Temp)
                If New FileInfo(Temp).Length < 1000000 Then Throw New Exception("下载文件过小，可能不完整")
                If Not String.IsNullOrWhiteSpace(ExpectedSha) AndAlso VoxSha256(Temp) <> ExpectedSha Then
                    Throw New Exception("SHA-256 校验不通过，已丢弃该文件")
                End If
                If File.Exists(Target) Then File.Delete(Target)
                File.Move(Temp, Target)
                Logger.Info($"[VoxLink] 自动下载 {Name} 完成（{Cat.Version}）：{Target}")
                Return Target
            Catch ex As Exception
                LastErr = ex
                Logger.Warn(ex, $"下载 {Name} 失败：{Url}")
                Try
                    If File.Exists(Temp) Then File.Delete(Temp)
                Catch
                End Try
            End Try
        Next
        Throw New Exception($"自动下载 {Name} 失败：" & If(LastErr IsNot Nothing, LastErr.Message, "无可用下载源"))
    End Function

    ''' <summary>执行一条一次性 VoxLink CLI 命令，返回结果信封 JSON。</summary>
    Public Function VoxRunOnce(Args As String, Optional TimeoutMs As Integer = 25000) As JObject
        If Not VoxLinkIsCliReady() Then VoxEnsureCli()
        'VoxLink CLI（Go）输出 UTF-8 中文，中文 Windows 默认按 GBK 解码会导致乱码甚至 JSON 解析失败
        Dim Psi As New ProcessStartInfo(CliPath, Args) With {
            .UseShellExecute = False, .CreateNoWindow = True,
            .RedirectStandardOutput = True, .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8,
            .StandardErrorEncoding = Encoding.UTF8,
            .WorkingDirectory = WorkFolder}
        Psi.EnvironmentVariables("VOXLINK_HOME") = WorkFolder
        Psi.EnvironmentVariables("VOXLINK_CLIENT_TYPE") = "TYWLauncher"
        Using P As New Process With {.StartInfo = Psi}
            If Not P.Start() Then Throw New Exception("无法启动 VoxLink CLI")
            '并发读取两个管道，避免 stdout / stderr 缓冲写满造成死锁
            Dim OutTask = P.StandardOutput.ReadToEndAsync()
            Dim ErrTask = P.StandardError.ReadToEndAsync()
            If Not P.WaitForExit(TimeoutMs) Then
                Try
                    P.Kill()
                Catch
                End Try
                Throw New Exception("VoxLink 命令超时")
            End If
            Dim Output As String = ""
            Dim ErrText As String = ""
            Try : Output = OutTask.Result : Catch : End Try
            Try : ErrText = ErrTask.Result.Trim() : Catch : End Try
            For Each Line In Output.Split(New String() {vbCrLf, vbLf}, StringSplitOptions.None)
                Dim Text = Line.Trim()
                If Text = "" OrElse Not Text.StartsWith("{") Then Continue For
                Try
                    Dim Obj = JObject.Parse(Text)
                    If Obj("ok") IsNot Nothing Then Return Obj
                Catch
                End Try
            Next
            '失败时带上真实输出片段，便于直接看到 CLI 的具体报错而不是笼统的「无输出」
            Dim Preview = Output.Trim()
            If Preview.Length > 300 Then Preview = Preview.Substring(0, 300) & "……"
            Dim Detail = If(ErrText <> "", ErrText, If(Preview <> "", Preview, "进程退出码 " & P.ExitCode & "，无输出"))
            Throw New Exception("VoxLink CLI 未返回有效结果：" & Detail)
        End Using
    End Function

    ''' <summary>拉取 VoxLink 公开大厅房间列表（第一页）。</summary>
    Public Function VoxFetchLobby() As List(Of JObject)
        Dim Total As Integer = 0
        Return VoxFetchLobby(1, 8, Total)
    End Function

    ''' <summary>拉取 VoxLink 公开大厅指定页的房间列表，并回传大厅房间总数。</summary>
    Public Function VoxFetchLobby(Page As Integer, Size As Integer, ByRef Total As Integer) As List(Of JObject)
        If Page < 1 Then Page = 1
        If Size < 1 Then Size = 8
        Dim Result = VoxRunOnce("lobby list --page " & Page & " --size " & Size)
        Dim List As New List(Of JObject)()
        Total = 0
        If Result Is Nothing OrElse Not CBool(Result("ok")) Then
            Throw New Exception(JStr(Result, "message"))
        End If
        Dim Data = Result("data")
        If TypeOf Data Is JObject Then
            Dim DataObj = CType(Data, JObject)
            If DataObj("total") IsNot Nothing Then Integer.TryParse(DataObj("total").ToString(), Total)
            Dim Rooms = DataObj("rooms")
            If TypeOf Rooms Is JArray Then
                For Each Item In CType(Rooms, JArray)
                    If TypeOf Item Is JObject Then List.Add(CType(Item, JObject))
                Next
            End If
        End If
        Return List
    End Function

    ''' <summary>启动常驻 VoxLink 房间会话，持续解析 ndjson 事件流。</summary>
    Public Function VoxStartSession(Args As String, State As VoxLinkSessionState,
                                    Optional OnUpdate As Action(Of VoxLinkSessionState) = Nothing,
                                    Optional OnExit As Action = Nothing) As Process
        VoxStopSession()
        If Not VoxLinkIsCliReady() Then VoxEnsureCli()
        Dim Psi As New ProcessStartInfo(CliPath, Args & " --events ndjson --timeout 0") With {
            .UseShellExecute = False, .CreateNoWindow = True,
            .RedirectStandardOutput = True, .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8,
            .StandardErrorEncoding = Encoding.UTF8,
            .WorkingDirectory = WorkFolder}
        Psi.EnvironmentVariables("VOXLINK_HOME") = WorkFolder
        Psi.EnvironmentVariables("VOXLINK_CLIENT_TYPE") = "TYWLauncher"
        Dim P As New Process With {.StartInfo = Psi, .EnableRaisingEvents = True}
        If Not P.Start() Then Throw New Exception("无法启动 VoxLink 联机会话")

        CurrentProcess = P
        State.Running = True
        State.Status = "连接中"
        State.Detail = ""
        State.AppendLog("已启动 VoxLink 内核：" & Args)

        Dim Notify As Action = Sub()
                                   If OnUpdate IsNot Nothing Then OnUpdate(State)
                               End Sub
        '「选择节点」长时间停留时给出一次可操作的提示，避免界面看起来像卡死
        Dim NodeWaitStart As DateTime = DateTime.MinValue
        Dim NodeHintShown As Boolean = False

        RunInNewThread(Sub()
                           Try
                               Do While Not P.StandardOutput.EndOfStream
                                   Dim Line = P.StandardOutput.ReadLine()
                                   If String.IsNullOrWhiteSpace(Line) OrElse Not Line.TrimStart().StartsWith("{") Then Continue Do
                                   Try
                                       Dim Obj = JObject.Parse(Line)
                                       Dim Ev = JStr(Obj, "event")
                                       If Ev <> "" Then
                                           Select Case Ev
                                               Case "session:state"
                                                   Dim St = JStr(Obj, "state")
                                                   If St = "idle" Then
                                                       State.Running = False
                                                       State.Detail = "会话已结束"
                                                   Else
                                                       State.Running = True
                                                       State.Status = St
                                                       State.IsHost = (St = "hosting")
                                                       Dim Room = Obj("room")
                                                       If TypeOf Room Is JObject Then
                                                           State.RoomCode = JStr(Room, "code")
                                                           State.RoomName = JStr(Room, "name")
                                                       End If
                                                   End If
                                                   State.AppendLog("房间状态：" & St)
                                               Case "conn:state"
                                                   State.Phase = JStr(Obj, "phase")
                                                   State.Status = JStr(Obj, "status")
                                                   State.Address = JStr(Obj, "address")
                                                   State.Detail = JStr(Obj, "detail")
                                                   If State.Status = "success" AndAlso State.Address <> "" Then
                                                       State.AppendLog("连接成功：" & State.Address & "（" & State.Phase & "）")
                                                       NodeWaitStart = DateTime.MinValue
                                                       NodeHintShown = False
                                                   Else
                                                       State.AppendLog("连接状态：" & State.Status & " / " & State.Phase)
                                                       Dim PhaseText = State.Phase & " " & State.Detail
                                                       Dim IsChoosingNode = PhaseText.Contains("选择节点") OrElse PhaseText.Contains("中继") OrElse
                                                           PhaseText.ToLowerInvariant.Contains("select") OrElse PhaseText.ToLowerInvariant.Contains("relay")
                                                       If IsChoosingNode Then
                                                           If NodeWaitStart = DateTime.MinValue Then NodeWaitStart = DateTime.Now
                                                       Else
                                                           NodeWaitStart = DateTime.MinValue
                                                           NodeHintShown = False
                                                       End If
                                                   End If
                                               Case "net:log"
                                                   State.AppendLog(JStr(Obj, "msg"))
                                           End Select
                                           If NodeWaitStart <> DateTime.MinValue AndAlso Not NodeHintShown AndAlso
                                               (DateTime.Now - NodeWaitStart).TotalSeconds >= 25 Then
                                               NodeHintShown = True
                                               State.AppendLog("VoxLink 正在自动选择打洞/中继节点（官方中继节点较少，网络受限时可能等待较久）。若一直停在这一步，可点「断开会话」后重试，或点「打开图形界面」检查中继状态。")
                                           End If
                                           Notify()
                                           ElseIf Obj("ok") IsNot Nothing Then
                                               If Not CBool(Obj("ok")) Then
                                                   State.Running = False
                                                   State.Detail = JStr(Obj, "message")
                                                   If State.Detail = "" Then State.Detail = JStr(Obj, "error")
                                                   State.AppendLog("命令失败：" & State.Detail)
                                                   Notify()
                                               Else
                                               Dim Data = Obj("data")
                                               If TypeOf Data Is JObject Then
                                                   Dim Code = JStr(Data, "code")
                                                   If Code <> "" Then State.RoomCode = Code
                                                   If JStr(Data, "joined") = "false" Then
                                                       State.Detail = "房主启用了模组同步门控，请在设置中调整 ModSync 模式或安装缺失模组"
                                                       State.AppendLog(State.Detail)
                                                       Notify()
                                                   End If
                                               End If
                                           End If
                                       End If
                                   Catch ex As Exception
                                       State.AppendLog("忽略无法解析的输出行：" & ex.Message)
                                   End Try
                               Loop
                           Catch ex As Exception
                               State.AppendLog("事件流中断：" & ex.Message)
                           Finally
                               State.Running = False
                               If String.IsNullOrWhiteSpace(State.Detail) Then
                                   Dim ExitCode As Integer = -1
                                   Try
                                       ExitCode = P.ExitCode
                                   Catch
                                   End Try
                                   State.Detail = "VoxLink 内核已退出（代码 " & ExitCode & "）"
                               End If
                               Notify()
                               If OnExit IsNot Nothing Then OnExit()
                           End Try
                       End Sub, "VoxLink Events")

        RunInNewThread(Sub()
                           Try
                               Do While Not P.StandardError.EndOfStream
                                   Dim Line = P.StandardError.ReadLine()
                                   If Not String.IsNullOrWhiteSpace(Line) Then
                                       State.AppendLog(Line)
                                       Notify()
                                   End If
                               Loop
                           Catch ex As Exception
                               Logger.Warn(ex, "读取 VoxLink 诊断输出失败")
                           End Try
                       End Sub, "VoxLink Stderr")
        Return P
    End Function

    Public Sub VoxStopSession()
        Dim P = CurrentProcess
        CurrentProcess = Nothing
        If P Is Nothing Then Return
        Try
            If Not P.HasExited Then P.Kill()
        Catch ex As Exception
            Logger.Warn(ex, "结束 VoxLink 会话失败")
        End Try
        Try
            P.Dispose()
        Catch
        End Try
    End Sub

    ''' <summary>启动 VoxLink 官方图形界面（单文件便携版，同样自动下载）。</summary>
    Public Sub VoxLaunchUi()
        Dim Exe = VoxEnsureUi()
        Dim Psi As New ProcessStartInfo(Exe) With {
            .WorkingDirectory = WorkFolder, .UseShellExecute = False}
        Psi.EnvironmentVariables("VOXLINK_HOME") = WorkFolder
        Psi.EnvironmentVariables("VOXLINK_CLIENT_TYPE") = "TYWLauncher"
        Process.Start(Psi)
    End Sub

    ''' <summary>转义命令行参数值，避免空格与引号破坏参数解析。</summary>
    Public Function VoxArg(Value As String) As String
        Dim Q As String = ChrW(34)
        Return Q & If(Value, "").Replace(Q, "").Replace(vbCr, "").Replace(vbLf, "") & Q
    End Function

End Module
