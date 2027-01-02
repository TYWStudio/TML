Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Text
Imports System.Threading

''' <summary>
''' 轻量 HTTP 静态文件服务器（基于 TcpListener，无需管理员权限与 URLACL）。
''' </summary>
Public Class HttpServer

    Public Event Log(Message As String)

    ''' <summary>单次更新码文件被 HTTP 请求改动（消耗/删除）时触发，用于管理界面实时刷新。</summary>
    Public Event BetaUpdateChanged

    Private Listener As TcpListener
    Private AcceptThread As Thread
    Public ReadOnly Property IsRunning As Boolean = False
    Public ReadOnly Property ListenPort As Integer = 5300
    Public ReadOnly Property RootFolder As String = ""
    ''' <summary>
    ''' 是否解析 HAProxy Proxy Protocol（v1 文本 / v2 二进制），用于放在 frp、nginx 等反向代理后获取真实客户端 IP。
    ''' </summary>
    Public Property EnableProxyProtocol As Boolean = False
    ''' <summary>
    ''' 客户端错误匿名上报的保存目录（User-Errors）。留空时默认为 www 的同级目录。
    ''' </summary>
    Public Property ReportFolder As String = ""
    ''' <summary>
    ''' 服务端分发的错误上报随机编号记录文件（ReportIds.txt）。每行：编号|设备码|发放时间。
    ''' 留空时保存在 User-Errors 同级目录的 ReportIds.txt。
    ''' </summary>
    Public Property ReportIdFile As String = ""
    ''' <summary>
    ''' 内测版用户名单文件（BetaUsers.txt）。每行：设备码|内测码|是否启用(1/0)|创建时间
    ''' </summary>
    Public Property BetaFile As String = ""
    ''' <summary>
    ''' 内测单次更新码文件（BetaUpdate.txt）。每行：设备码|更新码|状态(1可用/0已用)|创建时间
    ''' 更新码单次有效：校验通过时标记为已用，客户端上报更新完成后直接删除记录。
    ''' </summary>
    Public Property BetaUpdateFile As String = ""
    ''' <summary>更新码文件的读写锁（HTTP 处理线程与管理界面共用，防止并发写坏文件）。</summary>
    Public Shared ReadOnly BetaUpdateLock As New Object()
    ''' <summary>
    ''' 封禁名单文件（BannedUsers.txt）。每行：设备码|原因|封禁时间
    ''' </summary>
    Public Property BanFile As String = ""

    Private Shared ReadOnly ReportSaveLock As New Object()
    Private Shared ReadOnly ReportIdLock As New Object()

    Public Sub Start(Port As Integer, Root As String)
        If IsRunning Then Throw New InvalidOperationException("服务已在运行")
        _RootFolder = IO.Path.GetFullPath(Root)
        _ListenPort = Port
        Listener = New TcpListener(IPAddress.Any, Port)
        Listener.Start()
        _IsRunning = True
        AcceptThread = New Thread(AddressOf AcceptLoop) With {.IsBackground = True, .Name = "TYWServer AcceptLoop"}
        AcceptThread.Start()
        RaiseEvent Log($"服务已启动，监听端口 {Port}，内容目录 {Root}")
    End Sub

    Public Sub [Stop]()
        If Not IsRunning Then Return
        _IsRunning = False
        Try
            Listener.Stop()
        Catch
        End Try
        RaiseEvent Log("服务已停止")
    End Sub

    Private Sub AcceptLoop()
        While IsRunning
            Try
                Dim Client = Listener.AcceptTcpClient()
                Task.Run(Sub() HandleClient(Client))
            Catch ex As Exception
                If IsRunning Then RaiseEvent Log("接受连接失败：" & ex.Message)
            End Try
        End While
    End Sub

    Private Sub HandleClient(Client As TcpClient)
        Try
            Using C = Client
                C.ReceiveTimeout = 10000
                C.SendTimeout = 30000
                Dim Stream = C.GetStream()

                '读取请求头
                Dim Buffer(16383) As Byte
                Dim Total As Integer = 0, HeaderEnd As Integer = -1
                Dim RealIp As String = ""

                Total = Stream.Read(Buffer, 0, Buffer.Length)
                If Total = 0 Then Return

                'Proxy Protocol 解析（v1 文本 / v2 二进制）
                If EnableProxyProtocol Then
                    'V1：以 "PROXY " 开头
                    If Total >= 6 AndAlso Encoding.ASCII.GetString(Buffer, 0, 6) = "PROXY " Then
                        Dim Pos = FindCrLf(Buffer, Total)
                        While Pos < 0 AndAlso Total < Buffer.Length
                            Dim N = Stream.Read(Buffer, Total, Buffer.Length - Total)
                            If N = 0 Then Return
                            Total += N
                            Pos = FindCrLf(Buffer, Total)
                        End While
                        If Pos < 0 Then Return
                        Dim ProxyLine = Encoding.ASCII.GetString(Buffer, 0, Pos)
                        Dim PP = ProxyLine.Split(" "c)
                        If PP.Length >= 6 AndAlso PP(1).StartsWith("TCP") Then RealIp = PP(2)
                        Total = ConsumeHead(Buffer, Total, Pos + 2)
                        HeaderEnd = FindHeaderEnd(Buffer, Total)
                        'V2：二进制签名 0D 0A 0D 0A 00 0D 0A 51 55 49 54 0A
                    ElseIf Total >= 12 AndAlso Buffer(0) = 13 AndAlso Buffer(1) = 10 AndAlso Buffer(2) = 13 AndAlso Buffer(3) = 10 AndAlso
                        Buffer(4) = 0 AndAlso Buffer(5) = 13 AndAlso Buffer(6) = 10 AndAlso Buffer(7) = 81 AndAlso
                        Buffer(8) = 85 AndAlso Buffer(9) = 73 AndAlso Buffer(10) = 84 AndAlso Buffer(11) = 10 Then
                        While Total < 16
                            Dim N = Stream.Read(Buffer, Total, Buffer.Length - Total)
                            If N = 0 Then Return
                            Total += N
                        End While
                        Dim PLen As Integer = (Buffer(14) << 8) Or Buffer(15)
                        Dim HeaderLen As Integer = 16 + PLen
                        While Total < HeaderLen AndAlso Total < Buffer.Length
                            Dim N = Stream.Read(Buffer, Total, Math.Min(Buffer.Length - Total, HeaderLen - Total))
                            If N = 0 Then Return
                            Total += N
                        End While
                        If Total < HeaderLen Then Return
                        Dim Family As Integer = Buffer(13) >> 4 '0x1=AF_INET 0x2=AF_INET6
                        If PLen >= 12 AndAlso Family = 1 Then 'TCP4：源地址 16..19（网络字节序，直接解析）
                            Dim IpBytes(3) As Byte
                            Array.Copy(Buffer, 16, IpBytes, 0, 4)
                            RealIp = New IPAddress(IpBytes).ToString()
                        ElseIf PLen >= 36 AndAlso Family = 2 Then 'TCP6：源地址 16..31（网络字节序）
                            Dim IpBytes(15) As Byte
                            Array.Copy(Buffer, 16, IpBytes, 0, 16)
                            RealIp = New IPAddress(IpBytes).ToString()
                        End If
                        Total = ConsumeHead(Buffer, Total, HeaderLen)
                        HeaderEnd = FindHeaderEnd(Buffer, Total)
                    End If
                End If

                '★关键：无论是否启用 Proxy Protocol，都要先对已读到的数据做一次头部结束检测。
                '  若请求在首个数据包内完整到达（最常见情况），此处即可定位头部结束；
                '  否则才进入下面的循环继续读流。缺少这一步会导致完整请求被误判为未读完而卡死超时。
                If HeaderEnd < 0 Then HeaderEnd = FindHeaderEnd(Buffer, Total)
                While HeaderEnd < 0 AndAlso Total < Buffer.Length
                    Dim N = Stream.Read(Buffer, Total, Buffer.Length - Total)
                    If N = 0 Then Exit While
                    Total += N
                    HeaderEnd = FindHeaderEnd(Buffer, Total)
                End While
                If HeaderEnd < 0 Then Return

                Dim HeadText = Encoding.UTF8.GetString(Buffer, 0, HeaderEnd)
                '客户端是否要求给响应体加密（X-TYW-Enc: 1）。不带的照旧走明文，保证老客户端兼容。
                Dim WantsEnc As Boolean = NetCrypto.WantsEncryption(HeadText)
                Dim RequestLine = HeadText.Split(CChar(vbLf))(0).Trim
                Dim Parts = RequestLine.Split(" "c)
                If Parts.Length < 2 Then Return
                Dim RawPath = Parts(1).Split("?"c)(0)
                Dim Path = Uri.UnescapeDataString(RawPath).Replace("/", "\").TrimStart("\"c)
                If Path = "" Then Path = "Notice.cfg"

                '客户端错误匿名上报（POST /report）：按顺序保存到 User-Errors 文件夹
                If Parts(0).Equals("POST", StringComparison.OrdinalIgnoreCase) AndAlso
                    RawPath.TrimStart("/"c).Equals("report", StringComparison.OrdinalIgnoreCase) Then
                    HandleReport(Stream, HeadText, Buffer, Total, HeaderEnd, RealIp)
                    Return
                End If

                '错误上报随机编号分发（GET /reportid?ident=设备码）：编号只由服务端生成并记录
                If RawPath.TrimStart("/"c).StartsWith("reportid", StringComparison.OrdinalIgnoreCase) Then
                    HandleReportId(Stream, Parts(1), RealIp, WantsEnc)
                    Return
                End If

                '内测单次更新码（GET /betaupdate?ident=设备码&code=更新码[&ver=当前版本码][&done=1]）
                '★ 必须放在 beta 之前：/betaupdate 也以 beta 开头
                If RawPath.TrimStart("/"c).StartsWith("betaupdate", StringComparison.OrdinalIgnoreCase) Then
                    HandleBetaUpdate(Stream, Parts(1), RealIp, WantsEnc)
                    Return
                End If

                '内测码校验（GET /beta?ident=设备码&code=内测码）
                '★ 这里必须传完整的请求目标 Parts(1)（带 ?查询串），RawPath 已经把查询串切掉了
                If RawPath.TrimStart("/"c).StartsWith("beta", StringComparison.OrdinalIgnoreCase) Then
                    HandleBeta(Stream, Parts(1), RealIp, WantsEnc)
                    Return
                End If

                '封禁状态查询（GET /ban?ident=设备码）
                If RawPath.TrimStart("/"c).StartsWith("ban", StringComparison.OrdinalIgnoreCase) Then
                    HandleBan(Stream, Parts(1), RealIp, WantsEnc)
                    Return
                End If

                '防目录穿越
                Dim File = IO.Path.GetFullPath(IO.Path.Combine(RootFolder, Path))
                If Not File.StartsWith(RootFolder, StringComparison.OrdinalIgnoreCase) Then
                    WriteResponse(Stream, 403, "Forbidden", "text/plain; charset=utf-8")
                    RaiseEvent Log($"403 {RawPath}（路径非法）")
                    Return
                End If

                If Not IO.File.Exists(File) Then
                    WriteResponse(Stream, 404, "Not Found", "text/plain; charset=utf-8")
                    RaiseEvent Log($"404 {RawPath}")
                    Return
                End If

                '内测版程序分发保护：下载内测包必须携带 ?ident=设备码&key=内测码或更新码，
                '否则一律 403（老版本客户端不带凭据，也会一并拦下——修复「没有更新码照样能下载」的漏洞）
                Dim ExeName = IO.Path.GetFileName(File)
                '内测包判定：文件名里带 "-beta." 或 " Beta." 的一律按内测包处理
                '（exe / tar.gz / apk / zip 都适用，新增平台不用再回来补一条）
                If ExeName.IndexOf("-beta.", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                   ExeName.IndexOf(" Beta.", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    Dim Ident = QueryValue(Parts(1), "ident")
                    Dim Key = QueryValue(Parts(1), "key")
                    If IsBanned(Ident) <> "" Then
                        WriteResponse(Stream, 403, "Forbidden", "text/plain; charset=utf-8")
                        RaiseEvent Log($"403 {RawPath}（设备已被封禁）")
                        Return
                    End If
                    If Not BetaDownloadAllowed(Ident, Key) Then
                        WriteResponse(Stream, 403, "Forbidden", "text/plain; charset=utf-8")
                        RaiseEvent Log($"403 {RawPath}（缺少有效的内测码或更新码，{If(RealIp, "未知来源")}）")
                        Return
                    End If
                    RaiseEvent Log($"200 {RawPath}（内测版分发，凭据校验通过：{Ident}）")
                End If

                Dim Content = IO.File.ReadAllBytes(File)
                Dim Mime = GetMime(File)
                '文本类内容（Notice.cfg / config.json / news.json 等）按需加密；exe、图片不加密
                Dim Enc = WantsEnc AndAlso NetCrypto.ShouldEncrypt(File, Content.Length)
                If Enc Then
                    Content = NetCrypto.Encrypt(Content)
                    Mime = "application/octet-stream"
                End If
                Dim Head = "HTTP/1.1 200 OK" & vbCrLf &
                           $"Content-Type: {Mime}" & vbCrLf &
                           $"Content-Length: {Content.Length}" & vbCrLf &
                           If(Enc, "X-TYW-Enc: 1" & vbCrLf, "") &
                           "Cache-Control: no-cache" & vbCrLf &
                           "Connection: close" & vbCrLf & vbCrLf
                Dim HeadBytes = Encoding.UTF8.GetBytes(Head)
                Stream.Write(HeadBytes, 0, HeadBytes.Length)
                Stream.Write(Content, 0, Content.Length)
                Stream.Flush()
                Dim IpText As String = If(RealIp <> "", RealIp, If(Parts.Length > 0, ClientIp(HeadText), ""))
                RaiseEvent Log($"200 {RawPath}（{Math.Round(Content.Length / 1024)} KB，{IpText}）")
            End Using
        Catch ex As Exception
            RaiseEvent Log("请求处理失败：" & ex.Message)
        End Try
    End Sub

    ''' <summary>接收 POST /report 的错误匿名上报，按顺序写入 User-Errors 文件夹（无则创建）。</summary>
    Private Sub HandleReport(Stream As NetworkStream, HeadText As String, Buffer As Byte(), Total As Integer, HeaderEnd As Integer, RealIp As String)
        Try
            '解析 Content-Length
            Dim ContentLength As Integer = 0
            For Each Line In HeadText.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                If Line.ToLower.StartsWith("content-length:") Then
                    Integer.TryParse(Line.Substring(15).Trim, ContentLength)
                End If
            Next
            If ContentLength <= 0 OrElse ContentLength > 4 * 1024 * 1024 Then ContentLength = 4 * 1024 * 1024
            '读取请求体（头部后已带入缓冲区的部分 + 继续读流）
            Using Ms As New MemoryStream
                Dim Have = Total - (HeaderEnd + 4)
                If Have > 0 Then Ms.Write(Buffer, HeaderEnd + 4, Have)
                While Ms.Length < ContentLength
                    Dim N = Stream.Read(Buffer, 0, Buffer.Length)
                    If N <= 0 Then Exit While
                    Ms.Write(Buffer, 0, N)
                End While
                Dim BodyBytes = Ms.ToArray()
                Dim BodyText As String = Encoding.UTF8.GetString(BodyBytes)
                Dim DeviceCode As String = ExtractReportDeviceCode(BodyText)
                '优先使用客户端标题里携带的、由服务端分发的编号；老客户端没有编号时由服务端现发一个并补进标题
                Dim ReportId As String = ExtractReportId(BodyText)
                If ReportId = "" Then
                    ReportId = IssueReportId(DeviceCode)
                    BodyText = InjectReportIdToTitle(BodyText, ReportId)
                    BodyBytes = Encoding.UTF8.GetBytes(BodyText)
                Else
                    EnsureReportIdRecorded(ReportId, DeviceCode)
                End If
                Dim Saved As String = SaveReport(BodyBytes, ReportId)
                WriteResponse(Stream, 200, "OK", "text/plain; charset=utf-8")
                Dim IpText As String = If(RealIp <> "", RealIp, "未知来源")
                '客户端上报的第二行是「平台：」，解析出来写进日志，便于区分 Windows / Linux / macOS / Android
                Dim PlatformText As String = ""
                Try
                    For Each Line In BodyText.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                        If Line.StartsWith("平台：") Then
                            PlatformText = Line.Substring(3).Trim()
                            Exit For
                        End If
                    Next
                Catch
                End Try
                Dim PlatformHint As String = If(PlatformText = "", "", "，平台：" & PlatformText)
                RaiseEvent Log($"已收到错误匿名上报[{ReportId}]，保存为 User-Errors\{IO.Path.GetFileName(Saved)}（{IpText}{PlatformHint}，{Math.Round(BodyBytes.Length / 1024, 1)} KB）")
            End Using
        Catch ex As Exception
            Try
                WriteResponse(Stream, 500, "Report Save Failed", "text/plain; charset=utf-8")
            Catch
            End Try
            RaiseEvent Log("错误上报保存失败：" & ex.Message)
        End Try
    End Sub

    ''' <summary>
    ''' 内测码校验：GET /beta?ident=设备码&amp;code=内测码。
    ''' 成功返回 {"ok":true,"version_code":内测版版本码}，失败返回 {"ok":false,"msg":"原因"}。
    ''' 服务端把内测用户停用或删除后，客户端下次启动校验就会失败，从而被要求切回正式版。
    ''' </summary>
    Private Sub HandleBeta(Stream As NetworkStream, RawPath As String, RealIp As String, Encrypt As Boolean)
        Dim Ident As String = QueryValue(RawPath, "ident")
        Dim Code As String = QueryValue(RawPath, "code")
        Dim Ok As Boolean = False
        Dim Msg As String = ""
        If Ident = "" OrElse Code = "" Then
            Msg = "请求缺少设备码或内测码"
        ElseIf IsBanned(Ident) <> "" Then
            '封禁名单里的设备即使内测码正确也拒绝
            Msg = "该设备已被服务端封禁"
        ElseIf BetaFile = "" OrElse Not IO.File.Exists(BetaFile) Then
            Msg = "服务端还没有发放任何内测码"
        Else
            Try
                For Each Line In IO.File.ReadAllLines(BetaFile, Encoding.UTF8)
                    If Line.Trim = "" Then Continue For
                    Dim Row = Line.Split("|"c)
                    If Row.Length < 2 Then Continue For
                    If Not Row(0).Trim.Equals(Ident, StringComparison.OrdinalIgnoreCase) Then Continue For
                    If Not Row(1).Trim.Equals(Code, StringComparison.OrdinalIgnoreCase) Then
                        Msg = "内测码与设备码不匹配"
                        Exit For
                    End If
                    If Row.Length >= 3 AndAlso Row(2).Trim = "0" Then
                        Msg = "内测资格已被服务端停用"
                        Exit For
                    End If
                    Ok = True
                    Exit For
                Next
                If Not Ok AndAlso Msg = "" Then Msg = "该设备码没有内测资格，或内测码不正确"
            Catch ex As Exception
                Msg = "读取内测名单失败"
            End Try
        End If
        Try
            If Ok Then
                WriteJson(Stream, "{""ok"":true,""version_code"":" & ReadBetaVersionCode() & "}", Encrypt)
                RaiseEvent Log($"内测校验通过：{Ident}（{If(RealIp, "未知来源")}）")
            Else
                WriteJson(Stream, "{""ok"":false,""msg"":""" & JsonEscape(Msg) & """}", Encrypt)
                RaiseEvent Log($"内测校验失败：{Ident}，{Msg}（{If(RealIp, "未知来源")}）")
            End If
        Catch ex As Exception
            RaiseEvent Log("内测校验响应失败：" & ex.Message)
        End Try
    End Sub

    ''' <summary>
    ''' 内测单次更新码：GET /betaupdate?ident=设备码&amp;code=更新码[&amp;ver=当前版本码][&amp;done=1]。
    ''' 带 done=1 时是「更新完成上报」：直接删除对应记录。
    ''' 否则是校验：可用且客户端版本低于内测版版本码时标记为已用并返回 ok（已是最新则不消耗更新码）。
    ''' </summary>
    Private Sub HandleBetaUpdate(Stream As NetworkStream, RawPath As String, RealIp As String, Encrypt As Boolean)
        Dim Ident As String = QueryValue(RawPath, "ident")
        Dim Code As String = QueryValue(RawPath, "code")
        Dim VerText As String = QueryValue(RawPath, "ver")
        Dim Done As Boolean = QueryValue(RawPath, "done") = "1"
        Dim Ok As Boolean = False
        Dim Msg As String = ""
        Dim FileChanged As Boolean = False
        If Ident = "" OrElse Code = "" Then
            Msg = "请求缺少设备码或更新码"
        ElseIf IsBanned(Ident) <> "" Then
            Msg = "该设备已被服务端封禁"
        ElseIf BetaUpdateFile = "" OrElse Not IO.File.Exists(BetaUpdateFile) Then
            Msg = "服务端还没有发放任何更新码"
        Else
            Try
                SyncLock BetaUpdateLock
                    Dim Lines As New List(Of String)(IO.File.ReadAllLines(BetaUpdateFile, Encoding.UTF8))
                    Dim HitIndex As Integer = -1
                    For i = 0 To Lines.Count - 1
                        If Lines(i).Trim = "" Then Continue For
                        Dim Row = Lines(i).Split("|"c)
                        If Row.Length < 2 Then Continue For
                        If Row(0).Trim.Equals(Ident, StringComparison.OrdinalIgnoreCase) AndAlso
                           Row(1).Trim.Equals(Code, StringComparison.OrdinalIgnoreCase) Then
                            HitIndex = i
                            Exit For
                        End If
                    Next
                    If HitIndex < 0 Then
                        Msg = "更新码无效或已被使用"
                    ElseIf Done Then
                        '更新完成上报：删除记录
                        Lines.RemoveAt(HitIndex)
                        IO.File.WriteAllLines(BetaUpdateFile, Lines, New UTF8Encoding(False))
                        Ok = True
                        FileChanged = True
                    Else
                        '校验通过不消耗更新码：只有更新完成上报（done=1）才算用掉（删除记录）
                        '版本检查：已是最新时提示
                        Dim Ver As Integer = 0
                        Integer.TryParse(VerText.Trim, Ver)
                        Dim VerCode As Integer = ReadBetaVersionCode()
                        If VerCode > 0 AndAlso Ver >= VerCode Then
                            Msg = "你已经是内测版最新版本，无需使用更新码"
                        Else
                            Ok = True
                        End If
                    End If
                End SyncLock
            Catch ex As Exception
                Msg = "服务端处理更新码失败"
            End Try
        End If
        If FileChanged Then RaiseEvent BetaUpdateChanged()
        Try
            If Ok Then
                WriteJson(Stream, "{""ok"":true,""version_code"":" & ReadBetaVersionCode() & "}", Encrypt)
                If Done Then
                    RaiseEvent Log($"内测更新完成上报，已删除更新码 {Code}：{Ident}（{If(RealIp, "未知来源")}）")
                Else
                    RaiseEvent Log($"内测更新码校验通过：{Ident}，{Code}（{If(RealIp, "未知来源")}）")
                End If
            Else
                WriteJson(Stream, "{""ok"":false,""msg"":""" & JsonEscape(Msg) & """}", Encrypt)
                RaiseEvent Log($"内测更新码校验失败：{Ident}，{Msg}（{If(RealIp, "未知来源")}）")
            End If
        Catch ex As Exception
            RaiseEvent Log("内测更新码响应失败：" & ex.Message)
        End Try
    End Sub

    ''' <summary>
    ''' 内测版程序下载凭据校验：key 为该设备的内测资格码（启用中）或单次更新码（校验时已标记已用，任意状态均可）。
    ''' </summary>
    Private Function BetaDownloadAllowed(Ident As String, Key As String) As Boolean
        If Ident = "" OrElse Key = "" Then Return False
        Try
            '内测资格码（永久码，须启用中）
            If BetaFile <> "" AndAlso IO.File.Exists(BetaFile) Then
                For Each Line In IO.File.ReadAllLines(BetaFile, Encoding.UTF8)
                    If Line.Trim = "" Then Continue For
                    Dim Row = Line.Split("|"c)
                    If Row.Length < 2 Then Continue For
                    If Row(0).Trim.Equals(Ident, StringComparison.OrdinalIgnoreCase) AndAlso
                       Row(1).Trim.Equals(Key, StringComparison.OrdinalIgnoreCase) AndAlso
                       (Row.Length < 3 OrElse Row(2).Trim <> "0") Then Return True
                Next
            End If
            '单次更新码（设备码对得上即可，不要求可用状态）
            If BetaUpdateFile <> "" AndAlso IO.File.Exists(BetaUpdateFile) Then
                SyncLock BetaUpdateLock
                    For Each Line In IO.File.ReadAllLines(BetaUpdateFile, Encoding.UTF8)
                        If Line.Trim = "" Then Continue For
                        Dim Row = Line.Split("|"c)
                        If Row.Length < 2 Then Continue For
                        If Row(0).Trim.Equals(Ident, StringComparison.OrdinalIgnoreCase) AndAlso
                           Row(1).Trim.Equals(Key, StringComparison.OrdinalIgnoreCase) Then Return True
                    Next
                End SyncLock
            End If
        Catch
        End Try
        Return False
    End Function

    ''' <summary>
    ''' 查询设备码是否在封禁名单里。命中返回封禁原因，否则返回空字符串。
    ''' 名单每行：设备码|原因|封禁时间；原因可以为空。
    ''' </summary>
    Private Function IsBanned(Ident As String) As String
        If Ident = "" OrElse BanFile = "" OrElse Not IO.File.Exists(BanFile) Then Return ""
        Try
            For Each Line In IO.File.ReadAllLines(BanFile, Encoding.UTF8)
                If Line.Trim = "" Then Continue For
                Dim Row = Line.Split("|"c)
                If Row.Length < 1 Then Continue For
                If Row(0).Trim.Equals(Ident, StringComparison.OrdinalIgnoreCase) Then
                    Return If(Row.Length >= 2, Row(1).Trim, "")
                End If
            Next
        Catch
        End Try
        Return ""
    End Function

    ''' <summary>
    ''' 封禁状态查询：GET /ban?ident=设备码。
    ''' 返回 {"banned":true,"reason":"原因"} 或 {"banned":false}。
    ''' 客户端每次启动都会来查一次；查不到（名单里没有）就认为没被封禁。
    ''' </summary>
    Private Sub HandleBan(Stream As NetworkStream, RawPath As String, RealIp As String, Encrypt As Boolean)
        Dim Ident As String = QueryValue(RawPath, "ident")
        Dim Reason As String = IsBanned(Ident)
        Try
            If Reason <> "" Then
                WriteJson(Stream, "{""banned"":true,""reason"":""" & JsonEscape(Reason) & """}", Encrypt)
                RaiseEvent Log($"封禁查询命中：{Ident}，{If(Reason = "", "（无原因说明）", Reason)}（{If(RealIp, "未知来源")}）")
            Else
                WriteJson(Stream, "{""banned"":false}", Encrypt)
                '诊断：未命中时把名单文件状态写进日志，方便排查「服务端封了但客户端没拦住」
                Dim Diag As String = ""
                If BanFile = "" Then
                    Diag = "（未设置名单文件）"
                ElseIf Not IO.File.Exists(BanFile) Then
                    Diag = "（名单文件不存在）"
                Else
                    Try
                        Dim Count As Integer = 0
                        For Each Line In IO.File.ReadAllLines(BanFile, Encoding.UTF8)
                            If Line.Trim <> "" Then Count += 1
                        Next
                        If Count > 0 Then Diag = $"（名单 {Count} 行，无此设备）"
                    Catch
                    End Try
                End If
                RaiseEvent Log($"封禁查询：{Ident} 未被封禁{Diag}（{If(RealIp, "未知来源")}）")
            End If
        Catch ex As Exception
            RaiseEvent Log("封禁查询响应失败：" & ex.Message)
        End Try
    End Sub

    ''' <summary>从 Notice.cfg 第 6 段读内测版版本码（缺段时回退正式版码）。</summary>
    Private Function ReadBetaVersionCode() As Integer
        Try
            Dim NoticeFile = IO.Path.Combine(RootFolder, "Notice.cfg")
            If Not IO.File.Exists(NoticeFile) Then Return 0
            Dim Segments = IO.File.ReadAllText(NoticeFile, Encoding.UTF8).Split("|"c)
            Dim Raw As String = If(Segments.Length > 5, Segments(5), "")
            If Raw.Trim = "" Then Raw = If(Segments.Length > 2, Segments(2), "")
            Dim V As Integer
            Return If(Integer.TryParse(Raw.Trim, V), V, 0)
        Catch
            Return 0
        End Try
    End Function

    ''' <summary>取 URL 查询参数（RawPath 形如 /beta?ident=x&amp;code=y）。</summary>
    Private Shared Function QueryValue(RawPath As String, Key As String) As String
        Try
            Dim Idx = RawPath.IndexOf("?"c)
            If Idx < 0 Then Return ""
            For Each Pair In RawPath.Substring(Idx + 1).Split("&"c)
                Dim Eq = Pair.IndexOf("="c)
                If Eq <= 0 Then Continue For
                If Pair.Substring(0, Eq).Equals(Key, StringComparison.OrdinalIgnoreCase) Then
                    Return Uri.UnescapeDataString(Pair.Substring(Eq + 1)).Trim()
                End If
            Next
            Return ""
        Catch
            Return ""
        End Try
    End Function

    ''' <summary>JSON 字符串转义（消息里可能出现引号、换行）。</summary>
    Private Shared Function JsonEscape(Text As String) As String
        Dim Sb As New StringBuilder()
        For Each C In If(Text, "")
            Select Case C
                Case """"c : Sb.Append("\""")
                Case "\"c : Sb.Append("\\")
                Case ChrW(10) : Sb.Append("\n")
                Case ChrW(13) : Sb.Append("\r")
                Case ChrW(9) : Sb.Append("\t")
                Case Else : Sb.Append(C)
            End Select
        Next
        Return Sb.ToString()
    End Function

    Private Sub WriteJson(Stream As NetworkStream, Body As String, Optional Encrypt As Boolean = False)
        Dim BodyBytes = Encoding.UTF8.GetBytes(Body)
        Dim Mime As String = "application/json; charset=utf-8"
        If Encrypt Then
            BodyBytes = NetCrypto.Encrypt(BodyBytes)
            Mime = "application/octet-stream"
        End If
        Dim Head = "HTTP/1.1 200 OK" & vbCrLf &
                   $"Content-Type: {Mime}" & vbCrLf &
                   $"Content-Length: {BodyBytes.Length}" & vbCrLf &
                   If(Encrypt, "X-TYW-Enc: 1" & vbCrLf, "") &
                   "Cache-Control: no-cache" & vbCrLf &
                   "Connection: close" & vbCrLf & vbCrLf
        Dim HeadBytes = Encoding.UTF8.GetBytes(Head)
        Stream.Write(HeadBytes, 0, HeadBytes.Length)
        Stream.Write(BodyBytes, 0, BodyBytes.Length)
        Stream.Flush()
    End Sub

    ''' <summary>错误上报随机编号分发：GET /reportid?ident=设备码。</summary>
    ''' 编号固定由服务端用 CSPRNG 生成并记录到 ReportIds.txt，返回 {"ok":true,"id":"XXXX-XXXX-XXXX"}。
    ''' 客户端把编号写进上报 txt 的标题与编号行，服务端保存的文件名也带上该编号。
    Private Sub HandleReportId(Stream As NetworkStream, RawPath As String, RealIp As String, Encrypt As Boolean)
        Try
            Dim Ident = QueryValue(RawPath, "ident")
            Dim Id = IssueReportId(Ident)
            '上报编号是纯文本协议，不加密，保证任何版本客户端都能直接读取
            WriteJson(Stream, "{""ok"":true,""id"":""" & Id & """}", False)
            RaiseEvent Log($"已分发错误上报编号 {Id}（{If(Ident, "未知设备")}，{If(RealIp, "未知来源")}）")
        Catch ex As Exception
            RaiseEvent Log("分发错误上报编号失败：" & ex.Message)
            Try
                WriteJson(Stream, "{""ok"":false,""msg"":""" & JsonEscape(ex.Message) & """}", False)
            Catch
            End Try
        End Try
    End Sub

    ''' <summary>ReportIds.txt 的路径：优先用 MainWindow 指定的路径，否则放在 User-Errors 同级目录。</summary>
    Private Function ReportIdsFilePath() As String
        If ReportIdFile <> "" Then Return ReportIdFile
        Dim Dir = If(ReportFolder <> "", ReportFolder,
            IO.Path.Combine(IO.Path.GetDirectoryName(IO.Path.GetDirectoryName(RootFolder)), "User-Errors"))
        Return IO.Path.Combine(Dir, "ReportIds.txt")
    End Function

    ''' <summary>服务端生成一个新的随机编号（12 位十六进制，XXXX-XXXX-XXXX），并确保不与历史记录重复。</summary>
    Private Shared Function NewReportId() As String
        Dim Bytes(5) As Byte
        Using Rng As New System.Security.Cryptography.RNGCryptoServiceProvider()
            Rng.GetBytes(Bytes)
        End Using
        Dim Hex = BitConverter.ToString(Bytes).Replace("-", "")
        Return Hex.Substring(0, 4) & "-" & Hex.Substring(4, 4) & "-" & Hex.Substring(8, 4)
    End Function

    ''' <summary>发放并持久化一个随机编号，同时返回给客户端。</summary>
    Private Function IssueReportId(Ident As String) As String
        Dim Path = ReportIdsFilePath()
        SyncLock ReportIdLock
            Dim Lines As New List(Of String)
            Dim Used As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Try
                If IO.File.Exists(Path) Then
                    For Each Line In IO.File.ReadAllLines(Path, Encoding.UTF8)
                        If Line.Trim = "" Then Continue For
                        Lines.Add(Line)
                        Dim Row = Line.Split("|"c)
                        If Row.Length >= 1 Then Used.Add(Row(0).Trim)
                    Next
                End If
            Catch
            End Try
            Dim Id As String = ""
            For i = 1 To 20
                Dim Candidate = NewReportId()
                If Not Used.Contains(Candidate) Then Id = Candidate : Exit For
            Next
            If Id = "" Then Id = Guid.NewGuid().ToString("N").Substring(0, 12).ToUpperInvariant()
            Lines.Add(Id & "|" & If(Ident, "未知设备") & "|" & DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
            If Lines.Count > 10000 Then Lines.RemoveRange(0, Lines.Count - 10000)
            Try
                Dim Dir = IO.Path.GetDirectoryName(Path)
                If Dir <> "" AndAlso Not IO.Directory.Exists(Dir) Then IO.Directory.CreateDirectory(Dir)
                IO.File.WriteAllLines(Path, Lines, New UTF8Encoding(False))
            Catch ex As Exception
                RaiseEvent Log("保存错误上报编号记录失败：" & ex.Message)
            End Try
            Return Id
        End SyncLock
    End Function

    ''' <summary>若上报里带来了编号但未在发放记录中（例如历史缓存），补记一条，方便按编号查询。</summary>
    Private Sub EnsureReportIdRecorded(ReportId As String, Ident As String)
        If ReportId = "" Then Return
        Dim Path = ReportIdsFilePath()
        SyncLock ReportIdLock
            Try
                If IO.File.Exists(Path) Then
                    For Each Line In IO.File.ReadAllLines(Path, Encoding.UTF8)
                        If Line.StartsWith(ReportId & "|", StringComparison.OrdinalIgnoreCase) Then Return
                    Next
                End If
                Dim Dir = IO.Path.GetDirectoryName(Path)
                If Dir <> "" AndAlso Not IO.Directory.Exists(Dir) Then IO.Directory.CreateDirectory(Dir)
                IO.File.AppendAllText(Path, ReportId & "|" & If(Ident, "未知设备") & "|" & DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & vbCrLf, New UTF8Encoding(False))
            Catch ex As Exception
                RaiseEvent Log("补记错误上报编号失败：" & ex.Message)
            End Try
        End SyncLock
    End Sub

    ''' <summary>从上报文本中提取服务端分发的编号：优先「上报编号：」行，其次标题中的「｜编号 XXXX-XXXX-XXXX」。</summary>
    Private Shared Function ExtractReportId(Text As String) As String
        If String.IsNullOrEmpty(Text) Then Return ""
        Try
            For Each Line In Text.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                If Line.StartsWith("上报编号：") Then
                    Return SanitizeReportId(Line.Substring("上报编号：".Length).Trim)
                End If
            Next
            Dim FirstLine = Text.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)(0)
            Dim M = System.Text.RegularExpressions.Regex.Match(FirstLine, "编号[:：\s]*([0-9A-Fa-f]{4}(?:-[0-9A-Fa-f]{4}){2})")
            If M.Success Then Return SanitizeReportId(M.Groups(1).Value)
        Catch
        End Try
        Return ""
    End Function

    Private Shared Function SanitizeReportId(Id As String) As String
        If Id Is Nothing Then Return ""
        Dim Sb As New StringBuilder
        For Each C In Id.Trim.ToUpperInvariant
            If (C >= "0"c AndAlso C <= "9"c) OrElse (C >= "A"c AndAlso C <= "F"c) OrElse C = "-"c Then
                Sb.Append(C)
                If Sb.Length >= 32 Then Exit For
            End If
        Next
        Return Sb.ToString()
    End Function

    ''' <summary>从上报头部提取设备码（客户端上报格式第 5 行为「设备码：xxx」，见 ModSecret.ReportToServer）。</summary>
    Private Shared Function ExtractReportDeviceCode(Text As String) As String
        If String.IsNullOrEmpty(Text) Then Return ""
        Try
            Dim Head = Text.Substring(0, Math.Min(Text.Length, 1024))
            For Each Line In Head.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                If Line.StartsWith("设备码：") Then Return Line.Substring("设备码：".Length).Trim
            Next
        Catch
        End Try
        Return ""
    End Function

    ''' <summary>老客户端没有编号时，由服务端发放编号并补写到上报第一行标题里。</summary>
    Private Shared Function InjectReportIdToTitle(Text As String, ReportId As String) As String
        If String.IsNullOrEmpty(Text) Then Return "TYW Launcher 匿名上报｜编号 " & ReportId
        Dim Break = Text.IndexOf(vbCrLf, StringComparison.Ordinal)
        If Break < 0 Then Break = Text.IndexOf(vbLf, StringComparison.Ordinal)
        If Break < 0 Then Return Text.TrimEnd & "｜编号 " & ReportId
        Return Text.Substring(0, Break).TrimEnd & "｜编号 " & ReportId & Text.Substring(Break)
    End Function

    ''' <summary>把上报内容写入 User-Errors 文件夹，直接以错误编号命名（如 991B-86C1-4228.txt），返回保存路径。</summary>
    Private Function SaveReport(Body As Byte(), ReportId As String) As String
        Dim Dir As String = If(ReportFolder <> "", ReportFolder,
            IO.Path.Combine(IO.Path.GetDirectoryName(IO.Path.GetDirectoryName(RootFolder)), "User-Errors"))
        Dim SafeId As String = SanitizeReportId(ReportId)
        If SafeId = "" Then SafeId = "NOID"
        SyncLock ReportSaveLock
            Directory.CreateDirectory(Dir)
            Dim SavePath = IO.Path.Combine(Dir, SafeId & ".txt")
            '同一编号重复上报时顺延（编号-2.txt、编号-3.txt……），避免覆盖原始报告
            If IO.File.Exists(SavePath) Then
                Dim NextNum As Integer = 2
                While IO.File.Exists(IO.Path.Combine(Dir, SafeId & "-" & NextNum & ".txt"))
                    NextNum += 1
                End While
                SavePath = IO.Path.Combine(Dir, SafeId & "-" & NextNum & ".txt")
            End If
            IO.File.WriteAllBytes(SavePath, Body)
            Return SavePath
        End SyncLock
    End Function

    ''' <summary>在缓冲区前 Length 字节内查找 \r\n 的位置。</summary>
    Private Shared Function FindCrLf(Buffer As Byte(), Length As Integer) As Integer
        For i = 0 To Length - 2
            If Buffer(i) = 13 AndAlso Buffer(i + 1) = 10 Then Return i
        Next
        Return -1
    End Function

    ''' <summary>丢弃缓冲区前 Start 字节（代理头），把剩余数据前移并返回新长度。</summary>
    Private Shared Function ConsumeHead(Buffer As Byte(), Total As Integer, Start As Integer) As Integer
        Dim Remain = Total - Start
        If Remain > 0 Then Array.Copy(Buffer, Start, Buffer, 0, Remain)
        Array.Clear(Buffer, Remain, Buffer.Length - Remain)
        Return Remain
    End Function

    Private Function ClientIp(HeadText As String) As String
        For Each Line In HeadText.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
            If Line.ToLower.StartsWith("host:") Then Return Line.Substring(5).Trim
        Next
        Return ""
    End Function

    Private Shared Function FindHeaderEnd(Buffer As Byte(), Length As Integer) As Integer
        For i = 0 To Length - 4
            If Buffer(i) = 13 AndAlso Buffer(i + 1) = 10 AndAlso Buffer(i + 2) = 13 AndAlso Buffer(i + 3) = 10 Then Return i
        Next
        Return -1
    End Function

    Private Shared Function GetMime(File As String) As String
        Select Case IO.Path.GetExtension(File).ToLower
            Case ".cfg", ".txt" : Return "text/plain; charset=utf-8"
            Case ".json" : Return "application/json; charset=utf-8"
            Case ".exe" : Return "application/octet-stream"
            Case ".html", ".htm" : Return "text/html; charset=utf-8"
            Case ".png" : Return "image/png"
            Case ".jpg", ".jpeg" : Return "image/jpeg"
            Case Else : Return "application/octet-stream"
        End Select
    End Function

    Private Shared Sub WriteResponse(Stream As NetworkStream, Code As Integer, Reason As String, Mime As String)
        Dim Body = Encoding.UTF8.GetBytes(Code & " " & Reason)
        Dim Head = $"HTTP/1.1 {Code} {Reason}" & vbCrLf &
                   $"Content-Type: {Mime}" & vbCrLf &
                   $"Content-Length: {Body.Length}" & vbCrLf &
                   "Connection: close" & vbCrLf & vbCrLf
        Dim HeadBytes = Encoding.UTF8.GetBytes(Head)
        Stream.Write(HeadBytes, 0, HeadBytes.Length)
        Stream.Write(Body, 0, Body.Length)
    End Sub

End Class
