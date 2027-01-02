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

''' <summary>服务端 BT/catalog.json 中的一项下载内核（aria2c / aria2-next）。</summary>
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
    Public Property Aria2Next As New Dictionary(Of String, BtCatalogItem)()
End Class

''' <summary>下载内核类型：BT 使用 aria2c，ED2K 使用支持电驴网络的 aria2-next。</summary>
Public Enum P2PEngine
    Bt = 0
    Ed2k = 1
End Enum

''' <summary>单个 P2P 下载任务的进度快照。</summary>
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
    Public Property Engine As P2PEngine = P2PEngine.Bt

    Public ReadOnly Property Percent As Double
        Get
            If TotalLength <= 0 Then Return 0
            Return Math.Min(100.0, Math.Round(CompletedLength * 100.0 / TotalLength, 1))
        End Get
    End Property
End Class

''' <summary>
''' 百宝箱 BT / ED2K 下载内核：与 frpc / VoxLink 一样采用「首次使用自动下载」，
''' 从 TYW 服务端 BT/catalog.json 获取 aria2c（BT）与 aria2-next（ED2K），
''' 校验 SHA-256 与 PE 架构，失败回退官方发布包。
''' 通过本机回环地址的 aria2 兼容 JSON-RPC 添加任务、轮询进度并支持随时停止。
''' BT 支持：本地 .torrent 文件、magnet 磁力链接、.torrent / 直链 HTTP(S) URL；
''' ED2K 支持：ed2k://|file|...|/ 电驴链接。
''' </summary>
Module ModBtDownload

    Private Const DefaultVersion As String = "1.37.0"
    Private Const Ed2kVersion As String = "3.1.5"
    Private Const OfficialUrl64 As String = "https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-64bit-build1.zip"
    Private Const OfficialUrl32 As String = "https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-32bit-build1.zip"
    Private Const ProxyUrl64 As String = "https://gh-proxy.com/https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-64bit-build1.zip"
    Private Const ProxyUrl32 As String = "https://gh-proxy.com/https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-32bit-build1.zip"
    Private Const Ed2kOfficialUrl64 As String = "https://github.com/AnInsomniacy/aria2-next/releases/download/v3.1.5/aria2-next-3.1.5-windows-x86_64.exe"
    Private Const Ed2kProxyUrl64 As String = "https://gh-proxy.com/https://github.com/AnInsomniacy/aria2-next/releases/download/v3.1.5/aria2-next-3.1.5-windows-x86_64.exe"

    Private Const DefaultTrackers As String = "udp://tracker.opentrackr.org:1337/announce,udp://open.stealth.si:80/announce,udp://tracker.torrent.eu.org:451/announce,udp://tracker.moeking.me:6969/announce,udp://tracker.openbittorrent.com:6969/announce,https://tracker.gbitt.info:443/announce"

    Private CachedCatalog As BtCatalog = Nothing
    Private CurrentProcess As Process = Nothing
    Private CurrentState As BtTaskState = Nothing
    Private CurrentGid As String = ""
    Private CurrentSaveDir As String = ""
    Private CurrentEngine As P2PEngine = P2PEngine.Bt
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

    Private ReadOnly Property Ed2kArchKey As String
        Get
            Return If(Environment.Is64BitOperatingSystem, "x64", "x86")
        End Get
    End Property

    Public ReadOnly Property BtAria2cPath As String
        Get
            Return WorkFolder & "aria2c_" & ArchKey & ".exe"
        End Get
    End Property

    Public ReadOnly Property Ed2kAria2NextPath As String
        Get
            Return WorkFolder & "aria2next_" & Ed2kArchKey & ".exe"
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

    Public ReadOnly Property BtCurrentEngine As P2PEngine
        Get
            SyncLock SessionLock
                Return CurrentEngine
            End SyncLock
        End Get
    End Property

    ''' <summary>默认保存目录：系统「下载\BT下载」或「下载\ED2K下载」。</summary>
    Public Function BtDefaultSaveDirectory(Optional Engine As P2PEngine = P2PEngine.Bt) As String
        Return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) & "\Downloads\" &
               If(Engine = P2PEngine.Ed2k, "ED2K下载\", "BT下载\")
    End Function

    ''' <summary>默认保存文件完整路径（留空时按链接推断文件名）。</summary>
    Public Function P2PDefaultSaveFile(Source As String, Optional Engine As P2PEngine = P2PEngine.Bt) As String
        Dim Name = ""
        Dim Clean = If(Source, "").Trim()
        If Engine = P2PEngine.Ed2k AndAlso Clean.StartsWith("ed2k://", StringComparison.OrdinalIgnoreCase) Then
            Dim Parts = Clean.Split("|"c)
            If Parts.Length >= 3 Then Name = Parts(2)
        ElseIf Clean.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase) Then
            Dim Match = System.Text.RegularExpressions.Regex.Match(Clean, "(?:^|&)dn=([^&]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            If Match.Success Then
                Try
                    Name = Uri.UnescapeDataString(Match.Groups(1).Value.Replace("+", " "))
                Catch
                    Name = Match.Groups(1).Value
                End Try
            End If
        ElseIf Clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) OrElse Clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then
            Try
                Name = Path.GetFileName(New Uri(Clean).AbsolutePath)
            Catch
            End Try
        ElseIf File.Exists(Clean) Then
            Name = Path.GetFileNameWithoutExtension(Clean)
        End If
        If String.IsNullOrWhiteSpace(Name) Then Name = If(Engine = P2PEngine.Ed2k, "ED2K下载", "BT下载")
        Dim Invalid = Path.GetInvalidFileNameChars()
        Dim Sb As New StringBuilder()
        For Each Ch As Char In Name.Trim()
            If Invalid.Contains(Ch) OrElse Ch = ControlChars.Cr OrElse Ch = ControlChars.Lf Then
                Sb.Append("_"c)
            Else
                Sb.Append(Ch)
            End If
        Next
        Name = Sb.ToString().Trim("."c, " "c)
        If Name.Length > 120 Then Name = Name.Substring(0, 120)
        If String.IsNullOrWhiteSpace(Name) Then Name = If(Engine = P2PEngine.Ed2k, "ED2K下载", "BT下载")
        Return BtDefaultSaveDirectory(Engine) & Name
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
            Logger.Warn(ex, "校验下载内核架构失败")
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
        Req.Timeout = 60000
        Req.ReadWriteTimeout = 60000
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

    Private Function ParseCatalogJson(Raw As String) As BtCatalog
        Dim Json = JObject.Parse(Raw)
        Dim Cat = New BtCatalog With {.Version = If(BtJStr(Json, "version"), DefaultVersion)}
        Dim Trackers = TryCast(Json("trackers"), JArray)
        If Trackers IsNot Nothing Then
            For Each Item In Trackers
                Dim Text = Item.ToString().Trim()
                If Not String.IsNullOrWhiteSpace(Text) Then Cat.Trackers.Add(Text)
            Next
        End If
        Dim Sections As New List(Of KeyValuePair(Of String, Dictionary(Of String, BtCatalogItem)))()
        Sections.Add(New KeyValuePair(Of String, Dictionary(Of String, BtCatalogItem))("aria2c", Cat.Aria2c))
        Sections.Add(New KeyValuePair(Of String, Dictionary(Of String, BtCatalogItem))("aria2next", Cat.Aria2Next))
        For Each Pair In Sections
            Dim Section = TryCast(Json(Pair.Key), JObject)
            If Section IsNot Nothing Then
                For Each Prop In Section.Properties()
                    Pair.Value(Prop.Name) = New BtCatalogItem With {
                        .Url = BtJStr(Prop.Value, "url"),
                        .Sha256 = BtJStr(Prop.Value, "sha256").ToLowerInvariant(),
                        .Version = If(BtJStr(Prop.Value, "version"), Cat.Version)}
                Next
            End If
        Next
        Return Cat
    End Function

    ''' <summary>读取服务端 BT 分发目录，失败时使用本地缓存或内置官方地址。</summary>
    Public Function BtLoadCatalog(Optional Force As Boolean = False) As BtCatalog
        If Not Force AndAlso CachedCatalog IsNot Nothing Then Return CachedCatalog
        Dim Base = BtServerBase
        If Not String.IsNullOrWhiteSpace(Base) Then
            Try
                Dim Cat = ParseCatalogJson(BtHttpGet(Base & "BT/catalog.json"))
                DirectoryUtils.Create(WorkFolder)
                File.WriteAllText(CatalogCachePath, JObject.FromObject(New With {
                    .version = Cat.Version,
                    .trackers = Cat.Trackers,
                    .aria2c = Cat.Aria2c,
                    .aria2next = Cat.Aria2Next
                }).ToString(Formatting.None), Encoding.UTF8)
                CachedCatalog = Cat
                Return Cat
            Catch ex As Exception
                Logger.Warn(ex, "读取服务端 BT 目录失败，尝试本地缓存")
            End Try
        End If
        Try
            If File.Exists(CatalogCachePath) Then
                CachedCatalog = ParseCatalogJson(File.ReadAllText(CatalogCachePath, Encoding.UTF8))
                Return CachedCatalog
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
        Cat.Aria2Next("x64") = New BtCatalogItem With {.Url = Ed2kProxyUrl64, .Version = Ed2kVersion}
        Return Cat
    End Function

    ''' <summary>解析目录中的下载候选地址，相对路径自动拼接服务端地址。</summary>
    Private Function BtCatalogUrls(Item As BtCatalogItem, Arch As String, ParamArray Fallbacks As String()) As List(Of String)
        Dim Urls As New List(Of String)()
        If Item IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Item.Url) Then
            Dim Primary = Item.Url.Replace("{arch}", Arch)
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
        For Each F In Fallbacks
            If Not String.IsNullOrWhiteSpace(F) Then Urls.Add(F)
        Next
        Return Urls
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
            If BtCheckPeArch(Target, ArchKey = "x64") AndAlso
               (String.IsNullOrEmpty(ExpectedSha) OrElse BtSha256(Target) = ExpectedSha) Then Return Target
            Logger.Info("[BT] 本地 aria2c 与目录不匹配，重新下载")
        End If

        Dim Urls = BtCatalogUrls(Item, ArchKey,
                                 If(Not String.IsNullOrWhiteSpace(BtServerBase), BtServerBase & "BT/aria2c_" & ArchKey & ".exe", ""),
                                 If(ArchKey = "x64", ProxyUrl64, ProxyUrl32),
                                 If(ArchKey = "x64", OfficialUrl64, OfficialUrl32))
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

    ''' <summary>首次使用时自动下载 aria2-next.exe（ED2K 电驴内核），并校验 SHA-256 / PE 架构。</summary>
    Public Function Ed2kEnsureAria2Next() As String
        If Ed2kArchKey <> "x64" Then Throw New Exception("ED2K 下载内核仅支持 64 位 Windows 系统")
        Dim Target = Ed2kAria2NextPath
        DirectoryUtils.Create(WorkFolder)
        Dim Cat = BtLoadCatalog()
        Dim Item As BtCatalogItem = Nothing
        If Cat.Aria2Next.ContainsKey("x64") Then Item = Cat.Aria2Next("x64")
        Dim ExpectedSha = If(Item IsNot Nothing, Item.Sha256, "")

        If File.Exists(Target) AndAlso New FileInfo(Target).Length > 65536 Then
            If BtCheckPeArch(Target, True) AndAlso
               (String.IsNullOrEmpty(ExpectedSha) OrElse BtSha256(Target) = ExpectedSha) Then Return Target
            Logger.Info("[ED2K] 本地 aria2-next 与目录不匹配，重新下载")
        End If

        Dim Urls = BtCatalogUrls(Item, "x64",
                                 If(Not String.IsNullOrWhiteSpace(BtServerBase), BtServerBase & "BT/aria2next_x64.exe", ""),
                                 Ed2kProxyUrl64,
                                 Ed2kOfficialUrl64)
        Dim Temp = Target & ".downloading"
        Dim LastErr As Exception = Nothing
        For Each Url In Urls.Distinct()
            Try
                If File.Exists(Temp) Then File.Delete(Temp)
                BtHttpDownload(Url, Temp)
                If Not BtCheckPeArch(Temp, True) Then Throw New Exception("下载的 ED2K 内核架构不匹配")
                If Not String.IsNullOrEmpty(ExpectedSha) AndAlso BtSha256(Temp) <> ExpectedSha Then
                    Throw New Exception("下载的 ED2K 内核 SHA-256 校验失败")
                End If
                If File.Exists(Target) Then File.Delete(Target)
                File.Move(Temp, Target)
                Logger.Info($"[ED2K] 自动下载 aria2-next 完成：{Target}")
                Return Target
            Catch ex As Exception
                LastErr = ex
                Logger.Warn(ex, $"下载 aria2-next 失败：{Url}")
                Try
                    If File.Exists(Temp) Then File.Delete(Temp)
                Catch
                End Try
            End Try
        Next
        Throw New Exception("无法自动下载 ED2K 下载内核 aria2-next：" & If(LastErr IsNot Nothing, LastErr.Message, "无可用地址"))
    End Function

    ''' <summary>JSON-RPC 调用本机 aria2 / aria2-next 守护进程。</summary>
    Private Function BtRpc(MethodName As String, Params As JArray, Optional TimeoutMs As Integer = 5000) As JToken
        If RpcPort <= 0 OrElse String.IsNullOrEmpty(RpcSecret) Then Throw New Exception("下载内核未就绪")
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
        Return If(String.IsNullOrEmpty(Text), "", "（内核输出：" & Text & "）")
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
                Logger.Warn(ex, "下载进度回调失败")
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

    Private Function EngineLabel(Engine As P2PEngine) As String
        Return If(Engine = P2PEngine.Ed2k, "ED2K", "BT")
    End Function

    ''' <summary>启动一个 BT 下载任务。Source 可以是本地 .torrent 文件、magnet 链接或 http(s) 链接；SaveFile 为保存文件完整路径。</summary>
    Public Function BtStartDownload(Source As String, Optional SaveFile As String = "", Optional OnState As Action(Of BtTaskState) = Nothing) As Boolean
        Return P2PStartDownload(P2PEngine.Bt, Source, SaveFile, OnState)
    End Function

    ''' <summary>启动一个 ED2K 电驴下载任务。Source 为 ed2k://|file|...|/ 链接；SaveFile 为保存文件完整路径。</summary>
    Public Function Ed2kStartDownload(Source As String, Optional SaveFile As String = "", Optional OnState As Action(Of BtTaskState) = Nothing) As Boolean
        Return P2PStartDownload(P2PEngine.Ed2k, Source, SaveFile, OnState)
    End Function

    Private Function P2PStartDownload(Engine As P2PEngine, Source As String, SaveFile As String, OnState As Action(Of BtTaskState)) As Boolean
        Dim CleanSource = If(Source, "").Trim()
        If String.IsNullOrWhiteSpace(CleanSource) Then Throw New ArgumentException("请输入种子文件路径、下载链接或 ed2k 链接")
        If Engine = P2PEngine.Ed2k AndAlso Ed2kArchKey <> "x64" Then
            Throw New ArgumentException("ED2K 下载内核仅支持 64 位 Windows 系统")
        End If

        Dim IsFile = False
        Dim IsMagnet = False
        Dim IsEd2k = False
        If Engine = P2PEngine.Ed2k Then
            IsEd2k = CleanSource.StartsWith("ed2k://", StringComparison.OrdinalIgnoreCase) AndAlso CleanSource.Contains("|file|")
            If Not IsEd2k Then Throw New ArgumentException("ED2K 仅支持 ed2k://|file|文件名|大小|MD4哈希|/ 格式的文件链接")
        Else
            IsFile = File.Exists(CleanSource) AndAlso CleanSource.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)
            IsMagnet = CleanSource.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase)
            Dim IsHttp = CleanSource.StartsWith("http://", StringComparison.OrdinalIgnoreCase) OrElse CleanSource.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            If Not IsFile AndAlso Not IsMagnet AndAlso Not IsHttp Then
                Throw New ArgumentException("仅支持本地 .torrent 文件、magnet 磁力链接或 http(s) 种子/文件链接")
            End If
            If IsFile AndAlso New FileInfo(CleanSource).Length > 50 * 1024 * 1024 Then
                Throw New ArgumentException("种子文件超过 50 MB，请确认文件是否正确")
            End If
        End If

        Dim TargetFile = If(SaveFile, "").Trim()
        If String.IsNullOrWhiteSpace(TargetFile) Then TargetFile = P2PDefaultSaveFile(CleanSource, Engine)
        If Directory.Exists(TargetFile) OrElse TargetFile.EndsWith("\", StringComparison.Ordinal) OrElse TargetFile.EndsWith("/", StringComparison.Ordinal) Then
            TargetFile = Path.Combine(TargetFile.TrimEnd("\"c, "/"c), Path.GetFileName(P2PDefaultSaveFile(CleanSource, Engine)))
        End If
        Dim OutName = Path.GetFileName(TargetFile)
        Dim SaveDir = Path.GetDirectoryName(TargetFile)
        If String.IsNullOrWhiteSpace(SaveDir) Then SaveDir = BtDefaultSaveDirectory(Engine)
        If String.IsNullOrWhiteSpace(OutName) Then OutName = Path.GetFileName(P2PDefaultSaveFile(CleanSource, Engine))
        Directory.CreateDirectory(SaveDir)

        Dim Init As BtTaskState = Nothing
        SyncLock SessionLock
            If CurrentState IsNot Nothing AndAlso Not CurrentState.Finished AndAlso Not CurrentState.Failed AndAlso Not CurrentState.Stopped Then
                Return False
            End If
            CurrentEngine = Engine
            CurrentSaveDir = SaveDir
            CurrentGid = ""
            CurrentProcess = Nothing
            RpcPort = 0
            RpcSecret = ""
            Aria2LastError = ""
            StateCallback = OnState
            Init = New BtTaskState With {
                .Engine = Engine,
                .Name = OutName,
                .StatusText = "正在准备 " & EngineLabel(Engine) & " 下载内核……",
                .Detail = TargetFile
            }
            CurrentState = Init
        End SyncLock
        BtEmitState(Init)

        RunInNewThread(Sub() P2PWorker(Engine, CleanSource, SaveDir, OutName, IsFile, IsMagnet), EngineLabel(Engine) & " Download")
        Return True
    End Function

    Private Sub P2PWorker(Engine As P2PEngine, Source As String, SaveDir As String, OutName As String, IsFile As Boolean, IsMagnet As Boolean)
        Dim State As BtTaskState = Nothing
        Dim Proc As Process = Nothing
        Dim Label = EngineLabel(Engine)
        Try
            SyncLock SessionLock
                State = CurrentState
            End SyncLock
            If State Is Nothing Then Return

            Dim Exe = If(Engine = P2PEngine.Ed2k, Ed2kEnsureAria2Next(), BtEnsureAria2c())
            State.StatusText = "正在连接 " & Label & " 网络……"
            BtEmitState(State)

            RpcPort = BtPickFreePort()
            Dim RandBytes(15) As Byte
            Using Rng = RandomNumberGenerator.Create()
                Rng.GetBytes(RandBytes)
            End Using
            RpcSecret = BitConverter.ToString(RandBytes).Replace("-", "").ToLowerInvariant()

            Dim Args As New StringBuilder()
            Args.Append("--no-conf ")
            Args.Append("--enable-rpc ")
            Args.Append("--rpc-listen-all=false ")
            Args.Append("--rpc-listen-port=").Append(RpcPort).Append(" ")
            Args.Append("--rpc-secret=").Append(RpcSecret).Append(" ")
            Args.Append("--dir=""").Append(SaveDir.TrimEnd("\"c)).Append(""" ")
            Args.Append("--out=""").Append(OutName.Replace("""", "'")).Append(""" ")
            Args.Append("--continue ")
            Args.Append("--auto-file-renaming ")
            Args.Append("--allow-overwrite=false ")
            Args.Append("--file-allocation=none ")
            Args.Append("--summary-interval=0 ")
            Args.Append("--console-log-level=warn ")

            If Engine = P2PEngine.Bt Then
                Dim Cat = BtLoadCatalog()
                Dim TrackerText = If(Cat.Trackers.Count > 0, String.Join(",", Cat.Trackers), DefaultTrackers)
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
                Args.Append("--seed-time=0 ")
            Else
                'aria2-next：ED2K / Kad 网络，随机端口避免与本机其他客户端冲突
                Args.Append("--ed2k-port-mapping=false ")
                Args.Append("--ed2k-listen-port=0 ")
                Args.Append("--ed2k-udp-listen-port=0 ")
                Args.Append("--ed2k-max-connections=100 ")
            End If

            Dim Psi As New ProcessStartInfo(Exe, Args.ToString()) With {
                .WorkingDirectory = SaveDir,
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardError = True,
                .WindowStyle = ProcessWindowStyle.Hidden}
            Proc = Process.Start(Psi)
            If Proc Is Nothing Then Throw New Exception("无法启动 " & Label & " 下载内核进程")
            AddHandler Proc.ErrorDataReceived, AddressOf OnAria2Error
            Proc.BeginErrorReadLine()
            SyncLock SessionLock
                CurrentProcess = Proc
            End SyncLock

            '等待 RPC 服务就绪
            Dim Ready As Boolean = False
            For I As Integer = 1 To 60
                If Proc.HasExited Then Throw New Exception(Label & " 内核进程意外退出（代码 " & Proc.ExitCode & "）" & BtAria2ErrorDetail())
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
            If Not Ready Then Throw New Exception(Label & " 下载内核 RPC 启动超时" & BtAria2ErrorDetail())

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
            If String.IsNullOrEmpty(CurrentGid) Then Throw New Exception("下载内核未返回任务 GID")

            Dim Fields As New JArray()
            For Each F In {"gid", "status", "totalLength", "completedLength", "downloadSpeed", "connections", "errorMessage", "files", "bittorrent", "ed2k"}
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
                    If Proc.HasExited Then Throw New Exception(Label & " 内核已退出：" & ex.Message)
                    Continue While
                End Try
                If Info Is Nothing Then Continue While

                Dim RawStatus = BtJStr(Info, "status")
                State.CompletedLength = If(CLngSafe(BtJStr(Info, "completedLength")), 0L)
                State.TotalLength = If(CLngSafe(BtJStr(Info, "totalLength")), 0L)
                State.DownloadSpeed = If(CLngSafe(BtJStr(Info, "downloadSpeed")), 0L)
                State.Connections = If(CIntSafe(BtJStr(Info, "connections")), 0)
                State.ErrorMessage = BtJStr(Info, "errorMessage")

                Dim Ed2kInfo = TryCast(Info("ed2k"), JObject)
                If Ed2kInfo IsNot Nothing Then
                    Dim Ed2kName = BtJStr(Ed2kInfo, "name")
                    If Not String.IsNullOrWhiteSpace(Ed2kName) Then State.Name = Ed2kName
                End If
                If Engine = P2PEngine.Bt Then
                    Dim BtInfo = TryCast(Info("bittorrent"), JObject)
                    If BtInfo IsNot Nothing Then
                        Dim InfoDict = TryCast(BtInfo("info"), JObject)
                        Dim TorrentName = BtJStr(InfoDict, "name")
                        If Not String.IsNullOrWhiteSpace(TorrentName) Then State.Name = TorrentName
                    End If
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
                        If Engine = P2PEngine.Ed2k Then
                            State.StatusText = If(State.TotalLength > 0, "ED2K 下载中 " & State.Percent.ToString("0.0") & "%", "正在连接 ED2K 网络……")
                        Else
                            State.StatusText = If(State.TotalLength > 0, "下载中 " & State.Percent.ToString("0.0") & "%", "正在获取种子元数据（做种人数可能影响速度）")
                        End If
                        State.Detail = FormatSpeed(State.DownloadSpeed) & " · " & State.Connections & " 个连接"
                    Case "paused"
                        State.StatusText = "已暂停"
                    Case "complete"
                        State.CompletedLength = If(State.TotalLength > 0, State.TotalLength, State.CompletedLength)
                        State.StatusText = "下载完成"
                        State.Detail = "已保存至 " & SaveDir
                        State.Finished = True
                        BtEmitState(State)
                        Hint(Label & " 下载完成：" & State.Name & "（保存于 " & SaveDir & "）", HintType.Green)
                        BtShutdownRpc()
                        Return
                    Case "error"
                        State.Failed = True
                        State.StatusText = "下载失败"
                        State.Detail = If(String.IsNullOrWhiteSpace(State.ErrorMessage), Label & " 内核报告错误", State.ErrorMessage)
                        BtEmitState(State)
                        Logger.Error(New Exception(State.Detail), Label & " 下载失败")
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
            Logger.Error(ex, If(Engine = P2PEngine.Ed2k, "ED2K 下载失败", "BT 下载失败"))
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
                Logger.Warn(ex, "关闭下载内核失败")
            End Try
        End Try
    End Sub

    ''' <summary>停止当前下载任务并关闭下载内核守护进程。</summary>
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
