Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>服务端 BT/catalog.json 中的一项（aria2c 程序）。</summary>
Public Class BtCatalogItem
    Public Property Url As String = ""
    Public Property Sha256 As String = ""
    Public Property Version As String = "1.37.0"
End Class

''' <summary>服务端 BT 分发目录。</summary>
Public Class BtCatalog
    Public Property Version As String = "1.37.0"
    Public Property Trackers As New List(Of String)()
    Public Property Aria2c As New Dictionary(Of String, BtCatalogItem)()
End Class

''' <summary>单个 BT 下载任务的进度快照。</summary>
Public Class BtTaskState
    Public Property Gid As String = ""
    Public Property Name As String = ""
    Public Property StatusText As String = "准备中"
    Public Property CompletedLength As Long = 0
    Public Property TotalLength As Long = 0
    Public Property DownloadSpeed As Long = 0
    Public Property Connections As Integer = 0
    Public Property ErrorMessage As String = ""
    Public Property Finished As Boolean = False
    Public Property Failed As Boolean = False
    Public Property Stopped As Boolean = False
    Public Property Detail As String = ""

    Public ReadOnly Property Percent As Double
        Get
            If TotalLength <= 0 Then Return 0
            Return Math.Min(100.0, Math.Round(CompletedLength * 100.0 / TotalLength, 1))
        End Get
    End Property
End Class

''' <summary>
''' 百宝箱 BT 种子下载内核：与 frpc / VoxLink 一样采用「首次使用自动下载」，
''' 从 TYW 服务端 BT/catalog.json 获取 aria2c 并校验 SHA-256，失败回退官方发布包。
''' 通过本机回环地址的 aria2 JSON-RPC 添加任务、轮询进度并支持随时停止。
''' 支持：本地 .torrent 文件、magnet 磁力链接、.torrent / 直链 HTTP(S) URL。
''' </summary>
Module ModBtDownload

    Private Const DefaultVersion As String = "1.37.0"
    Private Const OfficialUrl64 As String = "https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-64bit-build1.zip"
    Private Const OfficialUrl32 As String = "https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-32bit-build1.zip"
    Private Const ProxyUrl64 As String = "https://gh-proxy.com/https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-64bit-build1.zip"
    Private Const ProxyUrl32 As String = "https://gh-proxy.com/https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-32bit-build1.zip"

    Private Const DefaultTrackers As String = "udp://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce,udp://tracker.torrent.eu.org:451/announce,udp://tracker.moeking.me:6969/announce,udp://tracker.openbittorrent.com:6969/announce,https://tracker.gbitt.info:443/announce"

    Private CachedCatalog As BtCatalog = Nothing
    Private CurrentProcess As Process = Nothing
    Private CurrentState As BtTaskState = Nothing
    Private CurrentGid As String = ""
    Private CurrentSaveDir As String = ""
    Private RpcPort As Integer = 0
    Private RpcSecret As String = ""
    Private StateCallback As Action(Of BtTaskState) = Nothing
    Private SessionLock As New Object()
    Private Aria2LastError As String = ""

    Private Sub OnAria2Error(sender As Object, e As DataReceivedEventArgs)
        If String.IsNullOrWhiteSpace(e.Data) Then Return
        SyncLock SessionLock
            Aria2LastError &= e.Data.Trim() & vbCrLf
            If Aria2LastError.Length > 1500 Then Aria2LastError = Aria2LastError.Substring(Aria2LastError.Length - 1500)
        End SyncLock
    End Sub

    Private ReadOnly Property WorkFolder As String
        Get
            Return Paths.AppDataThenName & "BT\"
        End Get
    End Property

    Private ReadOnly Property CatalogCachePath As String
        Get
            Return WorkFolder & "catalog.json"
        End Get
    End Property

    Private ReadOnly Property ArchKey As String
        Get
            Return If(Environment.Is64BitProcess, "x64", "x86")
        End Get
    End Property

    Public ReadOnly Property BtAria2cPath As String
        Get
            Return WorkFolder & "aria2c_" & ArchKey & ".exe"
        End Get
    End Property

    Public ReadOnly Property BtServerBase As String
        Get
            Dim S = ModSecret.ServerAddress
            If String.IsNullOrWhiteSpace(S) Then Return ""
            If Not S.EndsWith("/") Then S &= "/"
            Return S
        End Get
    End Property

    Public ReadOnly Property BtIsRunning As Boolean
        Get
            SyncLock SessionLock
                Return CurrentState IsNot Nothing AndAlso Not CurrentState.Finished AndAlso Not CurrentState.Failed AndAlso Not CurrentState.Stopped
            End SyncLock
        End Get
    End Property

    Public ReadOnly Property BtCurrentState As BtTaskState
        Get
            SyncLock SessionLock
                Return CurrentState
            End SyncLock
        End Get
    End Property

    Public ReadOnly Property BtCurrentSaveDirectory As String
        Get
            SyncLock SessionLock
                Return CurrentSaveDir
            End SyncLock
        End Get
    End Property

    ''' <summary>默认保存目录：系统「下载\BT下载」。</summary>
    Public Function BtDefaultSaveDirectory() As String
        Return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) & "\Downloads\BT下载\"
    End Function

    Private Function BtJStr(Token As JToken, ParamArray Keys As String()) As String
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

    Private Function BtSha256(FilePath As String) As String
        Using Sha = SHA256.Create()
            Using Stream = File.OpenRead(FilePath)
                Return BitConverter.ToString(Sha.ComputeHash(Stream)).Replace("-", "").ToLowerInvariant()
            End Using
        End Using
    End Function

    ''' <summary>校验 PE 可执行文件的目标架构，避免把 x86/x64 程序装错。</summary>
    Private Function BtCheckPeArch(FilePath As String, ExpectX64 As Boolean) As Boolean
        Try
            Using S = File.OpenRead(FilePath)
                If S.Length < 65536 Then Return False
                Dim Header(511) As Byte
                If S.Read(Header, 0, Header.Length) < 512 Then Return False
                If Header(0) <> &H4D OrElse Header(1) <> &H5A Then Return False
                Dim PeOffset = BitConverter.ToInt32(Header, &H3C)
                If PeOffset <= 0 OrElse PeOffset + 6 > Header.Length Then Return False
                If Header(PeOffset) <> &H50 OrElse Header(PeOffset + 1) <> &H45 Then Return False
                Dim Machine = BitConverter.ToUInt16(Header, PeOffset + 4)
                Dim IsX64 = (Machine = &H8664)
                Dim IsX86 = (Machine = &H14C)
                Return If(ExpectX64, IsX64, IsX86)
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "校验 aria2c 架构失败")
            Return False
        End Try
    End Function

    Private Function BtHttpGet(Url As String, Optional TimeoutMs As Integer = 15000) As String
        Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
        Req.Method = "GET"
        Req.Timeout = TimeoutMs
        Req.ReadWriteTimeout = TimeoutMs
        Req.UserAgent = $"TYWLauncher/{VersionBaseName}"
        Req.Accept = "application/json, text/plain, */*"
        Req.Headers(HttpRequestHeader.CacheControl) = "no-cache"
        Using Resp = CType(Req.GetResponse(), HttpWebResponse)
            Using Reader As New StreamReader(Resp.GetResponseStream(), Encoding.UTF8)
                Return Reader.ReadToEnd()
            End Using
        End Using
    End Function

    Private Sub BtHttpDownload(Url As String, Target As String)
        Dim Req = CType(WebRequest.Create(Url), HttpWebRequest)
        Req.Method = "GET"
        Req.Timeout = 45000
        Req.ReadWriteTimeout = 45000
        Req.AllowAutoRedirect = True
        Req.UserAgent = $"TYWLauncher/{VersionBaseName}"
        Using Resp = CType(Req.GetResponse(), HttpWebResponse)
            If CInt(Resp.StatusCode) >= 400 Then Throw New Exception("HTTP " & CInt(Resp.StatusCode))
            Using Src = Resp.GetResponseStream()
                Using Dst = New FileStream(Target, FileMode.Create, FileAccess.Write)
                    Src.CopyTo(Dst)
                End Using
            End Using
        End Using
        If New FileInfo(Target).Length < 65536 Then Throw New Exception("下载的程序体积异常")
    End Sub

    ''' <summary>读取服务端 BT 分发目录，失败时使用本地缓存或内置官方地址。</summary>
    Public Function BtLoadCatalog(Optional Force As Boolean = False) As BtCatalog
        If Not Force AndAlso CachedCatalog IsNot Nothing Then Return CachedCatalog
        Dim Base = BtServerBase
        If Not String.IsNullOrWhiteSpace(Base) Then
            Try
                Dim Json = JObject.Parse(BtHttpGet(Base & "BT/catalog.json"))
                Dim Cat = New BtCatalog With {.Version = If(BtJStr(Json, "version"), DefaultVersion)}
                Dim Trackers = TryCast(Json("trackers"), JArray)
                If Trackers IsNot Nothing Then
                    For Each Item In Trackers
                        Dim Text = Item.ToString().Trim()
                        If Not String.IsNullOrWhiteSpace(Text) Then Cat.Trackers.Add(Text)
                    Next
                End If
                Dim Aria2 = TryCast(Json("aria2c"), JObject)
                If Aria2 IsNot Nothing Then
                    For Each Prop In Aria2.Properties()
                        Cat.Aria2c(Prop.Name) = New BtCatalogItem With {
                            .Url = BtJStr(Prop.Value, "url"),
                            .Sha256 = BtJStr(Prop.Value, "sha256").ToLowerInvariant(),
                            .Version = If(BtJStr(Prop.Value, "version"), Cat.Version)}
                    Next
                End If
                DirectoryUtils.Create(WorkFolder)
                File.WriteAllText(CatalogCachePath, Json.ToString(Formatting.None), Encoding.UTF8)
                CachedCatalog = Cat
                Return Cat
            Catch ex As Exception
                Logger.Warn(ex, "读取服务端 BT 目录失败，尝试本地缓存")
            End Try
        End If
        Try
            If File.Exists(CatalogCachePath) Then
                Dim Json = JObject.Parse(File.ReadAllText(CatalogCachePath, Encoding.UTF8))
                Dim Cat = New BtCatalog With {.Version = If(BtJStr(Json, "version"), DefaultVersion)}
                Dim Trackers = TryCast(Json("trackers"), JArray)
                If Trackers IsNot Nothing Then
                    For Each Item In Trackers
                        Dim Text = Item.ToString().Trim()
                        If Not String.IsNullOrWhiteSpace(Text) Then Cat.Trackers.Add(Text)
                    Next
                End If
                Dim Aria2 = TryCast(Json("aria2c"), JObject)
                If Aria2 IsNot Nothing Then
                    For Each Prop In Aria2.Properties()
                        Cat.Aria2c(Prop.Name) = New BtCatalogItem With {
                            .Url = BtJStr(Prop.Value, "url"),
                            .Sha256 = BtJStr(Prop.Value, "sha256").ToLowerInvariant(),
                            .Version = If(BtJStr(Prop.Value, "version"), Cat.Version)}
                    Next
                End If
                CachedCatalog = Cat
                Return Cat
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取 BT 本地目录缓存失败")
        End Try
        CachedCatalog = BtBuiltInCatalog()
        Return CachedCatalog
    End Function

    Private Function BtBuiltInCatalog() As BtCatalog
        Dim Cat As New BtCatalog With {.Version = DefaultVersion}
        Cat.Aria2c("x64") = New BtCatalogItem With {.Url = ProxyUrl64, .Version = DefaultVersion}
        Cat.Aria2c("x86") = New BtCatalogItem With {.Url = ProxyUrl32, .Version = DefaultVersion}
        Return Cat
    End Function

    ''' <summary>首次使用时自动下载 aria2c.exe，并按目录 SHA-256 / PE 架构校验。</summary>
    Public Function BtEnsureAria2c() As String
        Dim Target = BtAria2cPath
        DirectoryUtils.Create(WorkFolder)
        Dim Cat = BtLoadCatalog()
        Dim Item As BtCatalogItem = Nothing
        If Cat.Aria2c.ContainsKey(ArchKey) Then Item = Cat.Aria2c(ArchKey)
        Dim ExpectedSha = If(Item IsNot Nothing, Item.Sha256, "")

        If File.Exists(Target) AndAlso New FileInfo(Target).Length > 65536 Then
            Dim ArchOk = BtCheckPeArch(Target, ArchKey = "x64")
            Dim ShaOk = String.IsNullOrEmpty(ExpectedSha) OrElse BtSha256(Target) = ExpectedSha
            If ArchOk AndAlso ShaOk Then Return Target
            Logger.Info("[BT] 本地 aria2c 与目录不匹配，重新下载")
        End If

        Dim Urls As New List(Of String)()
        If Item IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Item.Url) Then
            Dim Primary = Item.Url.Replace("{arch}", ArchKey)
            If Not Primary.StartsWith("http://", StringComparison.OrdinalIgnoreCase) AndAlso
               Not Primary.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then
                If Not String.IsNullOrWhiteSpace(BtServerBase) Then
                    Primary = BtServerBase & Primary.TrimStart("/"c)
                Else
                    Primary = ""
                End If
            End If
            If Not String.IsNullOrWhiteSpace(Primary) Then Urls.Add(Primary)
        End If
        If Not String.IsNullOrWhiteSpace(BtServerBase) Then
            Urls.Add(BtServerBase & "BT/aria2c_" & ArchKey & ".exe")
        End If
        Urls.Add(If(ArchKey = "x64", ProxyUrl64, ProxyUrl32))
        Urls.Add(If(ArchKey = "x64", OfficialUrl64, OfficialUrl32))

        Dim Temp = Target & ".downloading"
        Dim LastErr As Exception = Nothing
        For Each Url In Urls.Distinct()
            Try
                If File.Exists(Temp) Then File.Delete(Temp)
                If Url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) Then
                    Dim ZipTemp = Target & ".zip"
                    Try
                        BtHttpDownload(Url, ZipTemp)
                        Using Zip As System.IO.Compression.ZipArchive = System.IO.Compression.ZipFile.OpenRead(ZipTemp)
                            Dim Entry = Zip.Entries.FirstOrDefault(Function(e) e.Name.Equals("aria2c.exe", StringComparison.OrdinalIgnoreCase))
                            If Entry Is Nothing Then Throw New Exception("压缩包内没有 aria2c.exe")
                            Using S = Entry.Open()
                                Using D = New FileStream(Temp, FileMode.Create, FileAccess.Write)
                                    S.CopyTo(D)
                                End Using
                            End Using
                        End Using
                    Finally
                        Try
                            If File.Exists(ZipTemp) Then File.Delete(ZipTemp)
                        Catch
                        End Try
                    End Try
                Else
                    BtHttpDownload(Url, Temp)
                End If
                If Not BtCheckPeArch(Temp, ArchKey = "x64") Then Throw New Exception("下载的 aria2c 架构不匹配")
                If Not String.IsNullOrEmpty(ExpectedSha) AndAlso BtSha256(Temp) <> ExpectedSha Then
                    Throw New Exception("下载的 aria2c SHA-256 校验失败")
                End If
                If File.Exists(Target) Then File.Delete(Target)
                File.Move(Temp, Target)
                Logger.Info($"[BT] 自动下载 aria2c 完成：{Target}")
                Return Target
            Catch ex As Exception
                LastErr = ex
                Logger.Warn(ex, $"下载 aria2c 失败：{Url}")
                Try
                    If File.Exists(Temp) Then File.Delete(Temp)
                Catch
                End Try
            End Try
        Next
        Throw New Exception("无法自动下载 BT 下载内核 aria2c：" & If(LastErr IsNot Nothing, LastErr.Message, "无可用地址"))
    End Function

    ''' <summary>JSON-RPC 调用本机 aria2 守护进程。</summary>
    Private Function BtRpc(MethodName As String, Params As JArray, Optional TimeoutMs As Integer = 5000) As JToken
        If RpcPort <= 0 OrElse String.IsNullOrEmpty(RpcSecret) Then Throw New Exception("BT 下载内核未就绪")
        Dim ReqBody As New JObject From {
            {"jsonrpc", "2.0"},
            {"id", Guid.NewGuid().ToString("N")},
            {"method", MethodName},
            {"params", Params}
        }
        Dim Bytes = Encoding.UTF8.GetBytes(ReqBody.ToString(Formatting.None))
        Dim Req = CType(WebRequest.Create($"http://127.0.0.1:{RpcPort}/jsonrpc"), HttpWebRequest)
        Req.Method = "POST"
        Req.Timeout = TimeoutMs
        Req.ReadWriteTimeout = TimeoutMs
        Req.ContentType = "application/json; charset=utf-8"
        Req.Headers(HttpRequestHeader.CacheControl) = "no-cache"
        '本机回环 RPC 绝不能走系统代理，否则代理异常会表现为启动超时
        Req.Proxy = GlobalProxySelection.GetEmptyWebProxy()
        Req.ContentLength = Bytes.Length
        Using Stream = Req.GetRequestStream()
            Stream.Write(Bytes, 0, Bytes.Length)
        End Using
        Using Resp = CType(Req.GetResponse(), HttpWebResponse)
            Using Reader As New StreamReader(Resp.GetResponseStream(), Encoding.UTF8)
                Dim Json = JObject.Parse(Reader.ReadToEnd())
                Dim Err = Json("error")
                If Err IsNot Nothing AndAlso Err.Type <> JTokenType.Null Then
                    Throw New Exception(BtJStr(Err, "message"))
                End If
                Return Json("result")
            End Using
        End Using
    End Function

    Private Function BtRpcParams(ParamArray Values As Object()) As JArray
        Dim Arr As New JArray()
        Arr.Add("token:" & RpcSecret)
        For Each Value In Values
            If TypeOf Value Is JToken Then
                Arr.Add(CType(Value, JToken))
            ElseIf TypeOf Value Is Array Then
                Dim SubArr As New JArray()
                For Each Item In CType(Value, Array)
                    SubArr.Add(Item.ToString())
                Next
                Arr.Add(SubArr)
            Else
                Arr.Add(Value)
            End If
        Next
        Return Arr
    End Function

    Private Function BtAria2ErrorDetail() As String
        Dim Text = ""
        SyncLock SessionLock
            Text = Aria2LastError.Trim()
        End SyncLock
        Return If(String.IsNullOrEmpty(Text), "", "（aria2c 输出：" & Text & "）")
    End Function

    Private Sub BtEmitState(State As BtTaskState)
        SyncLock SessionLock
            CurrentState = State
        End SyncLock
        Dim Handler = StateCallback
        If Handler IsNot Nothing Then
            Try
                Handler(State)
            Catch ex As Exception
                Logger.Warn(ex, "BT 进度回调失败")
            End Try
        End If
    End Sub

    Private Function BtPickFreePort() As Integer
        Dim Listener As New TcpListener(IPAddress.Loopback, 0)
        Listener.Start()
        Dim Port = CType(Listener.LocalEndpoint, IPEndPoint).Port
        Listener.Stop()
        Return Port
    End Function

    ''' <summary>启动一个 BT 下载任务。Source 可以是本地 .torrent 文件、magnet 链接或 http(s) 链接。</summary>
    Public Function BtStartDownload(Source As String, Optional SaveDir As String = "", Optional OnState As Action(Of BtTaskState) = Nothing) As Boolean
        Dim CleanSource = If(Source, "").Trim()
        If String.IsNullOrWhiteSpace(CleanSource) Then Throw New ArgumentException("请输入种子文件路径或下载链接")
        If String.IsNullOrWhiteSpace(SaveDir) Then SaveDir = BtDefaultSaveDirectory()
        If Not SaveDir.EndsWith("\", StringComparison.Ordinal) Then SaveDir &= "\"
        Directory.CreateDirectory(SaveDir)

        Dim IsFile = File.Exists(CleanSource) AndAlso CleanSource.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)
        Dim IsMagnet = CleanSource.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase)
        Dim IsHttp = CleanSource.StartsWith("http://", StringComparison.OrdinalIgnoreCase) OrElse CleanSource.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        If Not IsFile AndAlso Not IsMagnet AndAlso Not IsHttp Then
            Throw New ArgumentException("仅支持本地 .torrent 文件、magnet 磁力链接或 http(s) 种子/文件链接")
        End If
        If IsFile AndAlso New FileInfo(CleanSource).Length > 50 * 1024 * 1024 Then
            Throw New ArgumentException("种子文件超过 50 MB，请确认文件是否正确")
        End If

        Dim Init As BtTaskState = Nothing
        SyncLock SessionLock
            If CurrentState IsNot Nothing AndAlso Not CurrentState.Finished AndAlso Not CurrentState.Failed AndAlso Not CurrentState.Stopped Then
                Return False
            End If
            CurrentSaveDir = SaveDir
            CurrentGid = ""
            CurrentProcess = Nothing
            RpcPort = 0
            RpcSecret = ""
            Aria2LastError = ""
            StateCallback = OnState
            Init = New BtTaskState With {
                .Name = If(IsFile, Path.GetFileName(CleanSource), If(IsMagnet, "磁力链接任务", CleanSource.Split("?"c)(0).Split("/"c).Last())),
                .StatusText = "正在准备 BT 下载内核……",
                .Detail = CleanSource
            }
            CurrentState = Init
        End SyncLock
        BtEmitState(Init)

        RunInNewThread(Sub() BtWorker(CleanSource, SaveDir, IsFile, IsMagnet), "BT Download")
        Return True
    End Function

    Private Sub BtWorker(Source As String, SaveDir As String, IsFile As Boolean, IsMagnet As Boolean)
        Dim State As BtTaskState = Nothing
        Dim Proc As Process = Nothing
        Try
            SyncLock SessionLock
                State = CurrentState
            End SyncLock
            If State Is Nothing Then Return

            Dim Exe = BtEnsureAria2c()
            State.StatusText = "正在连接 BT 网络……"
            BtEmitState(State)

            RpcPort = BtPickFreePort()
            Dim RandBytes(15) As Byte
            Using Rng = RandomNumberGenerator.Create()
                Rng.GetBytes(RandBytes)
            End Using
            RpcSecret = BitConverter.ToString(RandBytes).Replace("-", "").ToLowerInvariant()

            Dim Cat = BtLoadCatalog()
            Dim TrackerText = If(Cat.Trackers.Count > 0, String.Join(",", Cat.Trackers), DefaultTrackers)
            Dim Args As New StringBuilder()
            Args.Append("--no-conf=true ")
            Args.Append("--enable-rpc=true ")
            Args.Append("--rpc-listen-all=false ")
            Args.Append("--rpc-listen-port=").Append(RpcPort).Append(" ")
            Args.Append("--rpc-secret=").Append(RpcSecret).Append(" ")
            Args.Append("--dir=""").Append(SaveDir.TrimEnd("\"c)).Append(""" ")
            Args.Append("--continue=true ")
            Args.Append("--auto-file-renaming=true ")
            Args.Append("--allow-overwrite=false ")
            Args.Append("--follow-torrent=true ")
            Args.Append("--bt-save-metadata=true ")
            Args.Append("--enable-dht=true ")
            Args.Append("--enable-peer-exchange=true ")
            Args.Append("--bt-enable-lpd=true ")
            Args.Append("--bt-tracker=").Append(TrackerText).Append(" ")
            Args.Append("--bt-tracker-connect-timeout=10 ")
            Args.Append("--bt-tracker-timeout=10 ")
            Args.Append("--bt-max-peers=0 ")
            Args.Append("--max-connection-per-server=4 ")
            Args.Append("--split=16 ")
            Args.Append("--min-split-size=2M ")
            Args.Append("--disk-cache=32M ")
            Args.Append("--file-allocation=none ")
            Args.Append("--seed-time=0 ")
            Args.Append("--summary-interval=0 ")
            Args.Append("--console-log-level=warn ")

            Dim Psi As New ProcessStartInfo(Exe, Args.ToString()) With {
                .WorkingDirectory = SaveDir,
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardError = True,
                .WindowStyle = ProcessWindowStyle.Hidden}
            Proc = Process.Start(Psi)
            If Proc Is Nothing Then Throw New Exception("无法启动 aria2c 进程")
            AddHandler Proc.ErrorDataReceived, AddressOf OnAria2Error
            Proc.BeginErrorReadLine()
            SyncLock SessionLock
                CurrentProcess = Proc
            End SyncLock

            '等待 RPC 服务就绪
            Dim Ready As Boolean = False
            For I As Integer = 1 To 60
                If Proc.HasExited Then Throw New Exception("BT 内核进程意外退出（代码 " & Proc.ExitCode & "）" & BtAria2ErrorDetail())
                Try
                    Dim Ver = BtRpc("aria2.getVersion", New JArray("token:" & RpcSecret), 1500)
                    If Ver IsNot Nothing Then
                        Ready = True
                        Exit For
                    End If
                Catch ex As Exception
                    Thread.Sleep(250)
                End Try
            Next
            If Not Ready Then Throw New Exception("BT 下载内核 RPC 启动超时" & BtAria2ErrorDetail())

            Dim AddParams As JArray
            If IsFile Then
                Dim TorrentBytes = File.ReadAllBytes(Source)
                AddParams = BtRpcParams(Convert.ToBase64String(TorrentBytes))
                CurrentGid = BtJStr(BtRpc("aria2.addTorrent", AddParams), "gid")
            Else
                Dim UriList As New JArray()
                UriList.Add(Source)
                AddParams = BtRpcParams(UriList)
                CurrentGid = BtJStr(BtRpc("aria2.addUri", AddParams), "gid")
            End If
            If String.IsNullOrEmpty(CurrentGid) Then Throw New Exception("aria2 未返回任务 GID")

            Dim Fields As New JArray()
            For Each F In {"gid", "status", "totalLength", "completedLength", "downloadSpeed", "connections", "errorMessage", "files", "bittorrent"}
                Fields.Add(F)
            Next

            Dim LastUpdate As DateTime = DateTime.MinValue
            While True
                Thread.Sleep(1000)
                If Proc.HasExited AndAlso String.IsNullOrEmpty(CurrentGid) Then Exit While
                Dim Info As JToken = Nothing
                Try
                    Info = BtRpc("aria2.tellStatus", BtRpcParams(CurrentGid, Fields), 4000)
                Catch ex As Exception
                    If Proc.HasExited Then Throw New Exception("BT 内核已退出：" & ex.Message)
                    Continue While
                End Try
                If Info Is Nothing Then Continue While

                Dim RawStatus = BtJStr(Info, "status")
                State.CompletedLength = If(CLngSafe(BtJStr(Info, "completedLength")), 0L)
                State.TotalLength = If(CLngSafe(BtJStr(Info, "totalLength")), 0L)
                State.DownloadSpeed = If(CLngSafe(BtJStr(Info, "downloadSpeed")), 0L)
                State.Connections = If(CIntSafe(BtJStr(Info, "connections")), 0)
                State.ErrorMessage = BtJStr(Info, "errorMessage")

                Dim BtInfo = TryCast(Info("bittorrent"), JObject)
                If BtInfo IsNot Nothing Then
                    Dim InfoDict = TryCast(BtInfo("info"), JObject)
                    Dim TorrentName = BtJStr(InfoDict, "name")
                    If Not String.IsNullOrWhiteSpace(TorrentName) Then State.Name = TorrentName
                End If
                If String.IsNullOrWhiteSpace(State.Name) Then
                    Dim Files = TryCast(Info("files"), JArray)
                    If Files IsNot Nothing AndAlso Files.Count > 0 Then
                        Dim FirstPath = BtJStr(Files(0), "path")
                        If Not String.IsNullOrWhiteSpace(FirstPath) Then State.Name = Path.GetFileName(FirstPath)
                    End If
                End If

                Select Case RawStatus.ToLowerInvariant()
                    Case "active", "waiting"
                        State.StatusText = If(State.TotalLength > 0, "下载中 " & State.Percent.ToString("0.0") & "%", "正在获取种子元数据（做种人数可能影响速度）")
                        State.Detail = FormatSpeed(State.DownloadSpeed) & " · " & State.Connections & " 个连接"
                    Case "paused"
                        State.StatusText = "已暂停"
                    Case "complete"
                        State.CompletedLength = If(State.TotalLength > 0, State.TotalLength, State.CompletedLength)
                        State.StatusText = "下载完成"
                        State.Detail = "已保存至 " & SaveDir
                        State.Finished = True
                        BtEmitState(State)
                        Hint("BT 下载完成：" & State.Name & "（保存于 " & SaveDir & "）", HintType.Green)
                        BtShutdownRpc()
                        Return
                    Case "error"
                        State.Failed = True
                        State.StatusText = "下载失败"
                        State.Detail = If(String.IsNullOrWhiteSpace(State.ErrorMessage), "aria2 报告错误", State.ErrorMessage)
                        BtEmitState(State)
                        Logger.Error(New Exception(State.Detail), "BT 下载失败")
                        BtShutdownRpc()
                        Return
                    Case "removed"
                        State.Stopped = True
                        State.StatusText = "已停止"
                        BtEmitState(State)
                        BtShutdownRpc()
                        Return
                End Select

                If DateTime.Now - LastUpdate > TimeSpan.FromMilliseconds(900) Then
                    BtEmitState(State)
                    LastUpdate = DateTime.Now
                End If
            End While
        Catch ex As Exception
            Logger.Error(ex, "BT 下载失败")
            If State IsNot Nothing Then
                State.Failed = True
                State.StatusText = "下载失败"
                State.Detail = ex.Message
                BtEmitState(State)
            End If
            BtShutdownRpc()
        Finally
            Try
                If Proc IsNot Nothing AndAlso Not Proc.HasExited Then BtShutdownRpc()
            Catch ex As Exception
                Logger.Warn(ex, "关闭 BT 内核失败")
            End Try
        End Try
    End Sub

    ''' <summary>停止当前 BT 下载任务并关闭 aria2 守护进程。</summary>
    Public Sub BtStopDownload()
        Dim Gid = CurrentGid
        Dim State = CurrentState
        Try
            If Not String.IsNullOrEmpty(Gid) AndAlso RpcPort > 0 Then
                Try : BtRpc("aria2.forceRemove", BtRpcParams(Gid), 2000) : Catch : End Try
            End If
        Catch
        End Try
        BtShutdownRpc()
        If State IsNot Nothing Then
            State.Stopped = True
            State.StatusText = "已停止"
            State.Detail = "任务已由用户停止"
            BtEmitState(State)
        End If
    End Sub

    Private Sub BtShutdownRpc()
        Try
            If RpcPort > 0 AndAlso Not String.IsNullOrEmpty(RpcSecret) Then
                BtRpc("aria2.shutdown", New JArray("token:" & RpcSecret), 1500)
            End If
        Catch
        End Try
        Dim Proc = CurrentProcess
        Try
            If Proc IsNot Nothing AndAlso Not Proc.HasExited Then Proc.Kill()
        Catch
        End Try
        If Proc IsNot Nothing Then Try : Proc.Dispose() : Catch : End Try
        SyncLock SessionLock
            CurrentProcess = Nothing
        End SyncLock
    End Sub

    Private Function CLngSafe(Text As String) As Long?
        Dim V As Long
        If Long.TryParse(Text, V) Then Return V
        Return Nothing
    End Function

    Private Function CIntSafe(Text As String) As Integer?
        Dim V As Integer
        If Integer.TryParse(Text, V) Then Return V
        Return Nothing
    End Function

    ''' <summary>格式化下载速度。</summary>
    Public Function FormatSpeed(BytesPerSec As Long) As String
        If BytesPerSec < 1024 Then Return BytesPerSec & " B/s"
        If BytesPerSec < 1024 * 1024 Then Return (BytesPerSec / 1024.0).ToString("0.0") & " KB/s"
        Return (BytesPerSec / 1024.0 / 1024.0).ToString("0.0") & " MB/s"
    End Function

End Module
