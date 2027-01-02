Imports Newtonsoft.Json.Linq

''' <summary>
''' 基岩版（Minecraft for Windows UWP）的版本信息条目。
''' </summary>
Public Class BedrockVersionEntry

    ''' <summary>
    ''' 显示用版本号，如 "1.21.114"、"1.21.100.24"。
    ''' </summary>
    Public Version As String = ""

    ''' <summary>
    ''' 版本类型：Release（正式版）/ Preview（预览版）/ Beta（旧版测试）。
    ''' </summary>
    Public Type As String = ""

    ''' <summary>
    ''' 构建类型：UWP / GDK。仅 UWP 可通过 Add-AppxPackage 安装。
    ''' </summary>
    Public BuildType As String = ""

    ''' <summary>
    ''' 发布日期（ISO 格式字符串），可能为空。
    ''' </summary>
    Public ReleaseDate As String = ""

    ''' <summary>
    ''' 安装包 ID，如 "1.2111401"，可能为空。
    ''' </summary>
    Public Id As String = ""

    ''' <summary>
    ''' 各架构的 Update ID（FE3 用于换取下载直链）与 MD5。
    ''' Key 为架构名（x64/x86/arm），Value 为 (UpdateId, Md5)。
    ''' </summary>
    Public Variations As New Dictionary(Of String, KeyValuePair(Of String, String))

    ''' <summary>
    ''' 获取指定架构的 Update ID，若该架构不可用则返回 Nothing。
    ''' </summary>
    Public Function GetUpdateId(Arch As String) As String
        Dim Var As KeyValuePair(Of String, String) = Nothing
        If Variations.TryGetValue(Arch, Var) AndAlso Not String.IsNullOrEmpty(Var.Key) Then Return Var.Key
        Return Nothing
    End Function

    ''' <summary>
    ''' 获取指定架构的 MD5 校验值，可能返回空字符串。
    ''' </summary>
    Public Function GetMd5(Arch As String) As String
        Dim Var As KeyValuePair(Of String, String) = Nothing
        If Variations.TryGetValue(Arch, Var) Then Return Var.Value
        Return ""
    End Function

End Class

Public Module ModBedrock

#Region "常量"

    ''' <summary>
    ''' mcappx.com 提供的基岩版版本库 JSON 数据源（v2）。
    ''' </summary>
    Public Const BedrockListUrl As String = "https://data.mcappx.com/v2/bedrock.json"

    ''' <summary>
    ''' FE3 secured 端点，用于将 Update ID 换取下载直链。
    ''' </summary>
    Public Const Fe3Secured As String = "https://fe3cr.delivery.mp.microsoft.com/ClientWebService/client.asmx/secured"

    ''' <summary>
    ''' 正式版的包家族名。
    ''' </summary>
    Public Const PfnRetail As String = "Microsoft.MinecraftUWP_8wekyb3d8bbwe"

    ''' <summary>
    ''' 预览版的包家族名。
    ''' </summary>
    Public Const PfnPreview As String = "Microsoft.MinecraftWindowsBeta_8wekyb3d8bbwe"

    ''' <summary>
    ''' 基岩版实例的目录名，与 Java 版一样以版本号命名，如 "基岩版 1.21.114"。
    ''' </summary>
    Public Function BedrockInstanceName(Entry As BedrockVersionEntry) As String
        Return "基岩版 " & Entry.Version
    End Function

    ''' <summary>
    ''' 基岩版实例的版本文件夹，与 Java 版一样位于 versions\版本名\。
    ''' </summary>
    Public Function BedrockInstanceFolder(Entry As BedrockVersionEntry) As String
        Return PathUtils.AddSlashSuffix(McFolderSelected) & "versions\" & BedrockInstanceName(Entry) & "\"
    End Function

    ''' <summary>
    ''' 基岩版安装包的存放目录，位于对应实例的版本文件夹下。
    ''' </summary>
    Public Function BedrockPackageFolder(Entry As BedrockVersionEntry) As String
        Return BedrockInstanceFolder(Entry) & "bedrock\"
    End Function

    ''' <summary>
    ''' 基岩版游戏本体的解压目录，严格限制在该版本的 bedrock\game\ 下，多个版本互不覆盖。
    ''' </summary>
    Public Function BedrockGameFolder(Entry As BedrockVersionEntry) As String
        Return BedrockPackageFolder(Entry) & "game\"
    End Function

    ''' <summary>版本列表的本地缓存文件，网络不稳定时也能显示版本。</summary>
    Private ReadOnly Property VersionCachePath As String
        Get
            Return Paths.AppDataThenName & "BedrockVersionCache.json"
        End Get
    End Property

#End Region

#Region "版本列表"

    ''' <summary>
    ''' 已加载的版本列表缓存（已按日期降序排列）。
    ''' </summary>
    Public VersionList As List(Of BedrockVersionEntry)

    ''' <summary>
    ''' 版本列表的加载时间，用于缓存。
    ''' </summary>
    Private VersionListTime As New DateTime(0)

    ''' <summary>
    ''' 拉取并解析基岩版版本列表。
    ''' 仅保留 UWP 构建（GDK 的 msixvc 无法通过 Add-AppxPackage 安装）。
    ''' 失败时抛出异常。
    ''' </summary>
    Public Function BedrockVersionListLoad(Optional Force As Boolean = False) As List(Of BedrockVersionEntry)
        If Not Force AndAlso VersionList IsNot Nothing AndAlso VersionList.Count > 0 AndAlso
           (DateTime.Now - VersionListTime).TotalMinutes < 10 Then
            Return VersionList
        End If
        Dim JsonText As String = ""
        Dim FromCache As Boolean = False
        For Attempt = 1 To 3
            Try
                JsonText = NetRequestByClientRetry(BedrockListUrl, RequireJson:=True)
                If Not String.IsNullOrWhiteSpace(JsonText) Then Exit For
            Catch ex As Exception
                Logger.Warn(ex, $"第 {Attempt} 次获取基岩版版本列表失败")
                If Attempt < 3 Then Thread.Sleep(600 * Attempt)
            End Try
        Next
        If String.IsNullOrWhiteSpace(JsonText) Then
            '网络不稳定时退回本地缓存，避免页面空白
            Try
                If FileUtils.Exists(VersionCachePath) Then
                    JsonText = FileUtils.ReadAsString(VersionCachePath)
                    FromCache = Not String.IsNullOrWhiteSpace(JsonText)
                    If FromCache Then Logger.Info("[Bedrock] 网络不可用，改用本地缓存的版本列表")
                End If
            Catch ex As Exception
                Logger.Warn(ex, "读取基岩版版本列表缓存失败")
            End Try
        End If
        If String.IsNullOrWhiteSpace(JsonText) Then
            Throw New WebException("无法获取基岩版版本列表，请检查网络后点击刷新重试")
        End If
        Dim Result As List(Of BedrockVersionEntry) = Nothing
        Try
            Result = BedrockParseVersionJson(JsonText)
        Catch ex As Exception
            Logger.Warn(ex, "解析基岩版版本列表失败")
            Result = Nothing
        End Try
        If Result Is Nothing OrElse Result.Count = 0 Then
            '线上 JSON 结构变化或残缺时尝试缓存
            Try
                If FileUtils.Exists(VersionCachePath) Then
                    Dim Cached = BedrockParseVersionJson(FileUtils.ReadAsString(VersionCachePath))
                    If Cached.Count > 0 Then
                        Logger.Info("[Bedrock] 线上数据暂不可用，改用本地缓存的版本列表")
                        Return BedrockVersionListSet(Cached, True)
                    End If
                End If
            Catch ex As Exception
                Logger.Warn(ex, "解析基岩版版本列表缓存失败")
            End Try
            Throw New Exception("基岩版版本列表暂时不可用，请稍后刷新重试")
        End If
        If Not FromCache Then
            Try
                DirectoryUtils.Create(Paths.AppDataThenName)
                FileUtils.Write(VersionCachePath, JsonText)
            Catch ex As Exception
                Logger.Warn(ex, "保存基岩版版本列表缓存失败")
            End Try
        End If
        Return BedrockVersionListSet(Result, FromCache)
    End Function

    Private Function BedrockVersionListSet(List As List(Of BedrockVersionEntry), UseCache As Boolean) As List(Of BedrockVersionEntry)
        VersionList = List
        VersionListTime = If(UseCache, New DateTime(0), DateTime.Now) '缓存不阻塞后续联网刷新
        Logger.Info($"[Bedrock] 版本列表加载完成，共 {List.Count} 个版本" & If(UseCache, "（缓存）", ""))
        Return List
    End Function

    ''' <summary>把 mcappx 的 JSON 解析为版本条目；单个条目损坏不影响其它版本。</summary>
    Private Function BedrockParseVersionJson(JsonText As String) As List(Of BedrockVersionEntry)
        Dim Json As JObject = JObject.Parse(JsonText)
        Dim Data As JObject = TryCast(If(Json("From_mcappx.com"), Json), JObject)
        If Data Is Nothing Then Data = Json
        Dim Result As New List(Of BedrockVersionEntry)
        For Each Prop As JProperty In Data.Properties()
            Try
                Dim Ver As JObject = TryCast(Prop.Value, JObject)
                If Ver Is Nothing Then Continue For
                Dim Entry As New BedrockVersionEntry With {
                    .Version = Prop.Name,
                    .Type = If(Ver("Type")?.ToString(), ""),
                    .BuildType = If(Ver("BuildType")?.ToString(), "UWP"),
                    .ReleaseDate = If(Ver("Date")?.ToString(), ""),
                    .Id = If(Ver("ID")?.ToString(), "")
                }
                Dim Vars As JArray = TryCast(Ver("Variations"), JArray)
                If Vars Is Nothing Then Continue For
                For Each VarToken As JToken In Vars
                    Dim Var As JObject = TryCast(VarToken, JObject)
                    If Var Is Nothing Then Continue For
                    Dim Arch As String = If(Var("Arch")?.ToString(), "")
                    Dim Status As Integer = Val(If(Var("ArchivalStatus")?.ToString(), "0"))
                    Dim Metas As JArray = TryCast(Var("MetaData"), JArray)
                    If Arch = "" OrElse Metas Is Nothing OrElse Status < 1 Then Continue For
                    'UWP 条目的 MetaData 为 Update ID（GUID），GDK 条目为直链 URL
                    Dim UpdateIdOrUrl As String = Nothing
                    For Each Meta As JToken In Metas
                        Dim S As String = Meta?.ToString()
                        If S Is Nothing OrElse S = "" Then Continue For
                        If S.StartsWithF("http") Then
                            UpdateIdOrUrl = BedrockFixDownloadUrl(S)
                            Exit For
                        End If
                        If S.Length = 36 AndAlso S.Count(Function(c) c = "-"c) = 4 Then
                            UpdateIdOrUrl = S
                            Exit For
                        End If
                    Next
                    If UpdateIdOrUrl Is Nothing Then Continue For
                    Dim Md5 As String = If(Var("MD5")?.ToString(), "").ToLower
                    Entry.Variations(Arch) = New KeyValuePair(Of String, String)(UpdateIdOrUrl, Md5)
                Next
                If Entry.Variations.Any Then Result.Add(Entry)
            Catch ex As Exception
                Logger.Warn(ex, "解析基岩版版本条目失败（" & Prop.Name & "）")
            End Try
        Next
        Return SortByReleaseDate(Result)
    End Function

    Private Function SortByReleaseDate(List As List(Of BedrockVersionEntry)) As List(Of BedrockVersionEntry)
        Return List.OrderByDescending(Function(e) If(e.ReleaseDate, "")).ToList()
    End Function

    ''' <summary>
    ''' 按渠道筛选版本列表。
    ''' </summary>
    ''' <param name="Preview">True 为预览版/旧测试版，False 为正式版。</param>
    Public Function BedrockVersionFilter(Preview As Boolean, Optional Force As Boolean = False) As List(Of BedrockVersionEntry)
        Dim All = BedrockVersionListLoad(Force)
        If Preview Then
            Return All.Where(Function(e) e.Type = "Preview" OrElse e.Type = "Beta").ToList()
        Else
            Return All.Where(Function(e) e.Type = "Release").ToList()
        End If
    End Function

#End Region

#Region "FE3 直链获取"

    ''' <summary>
    ''' 修正微软 CDN 下载域名。
    ''' mcappx.com 版本库中 GDK（msixvc）直链使用 assets1.xboxlive.cn，该域名目前对未签名请求统一返回 403 Forbidden；
    ''' 同一路径换用国际域名 assets1.xboxlive.com 可正常下载，因此在这里统一归一化。
    ''' </summary>
    Public Function BedrockFixDownloadUrl(Url As String) As String
        If String.IsNullOrWhiteSpace(Url) Then Return Url
        Return Text.RegularExpressions.Regex.Replace(Url, "(?i)(https?://assets\d+\.)xboxlive\.cn", "$1xboxlive.com")
    End Function

    ''' <summary>
    ''' 通过 FE3 GetExtendedUpdateInfo2 将 Update ID 换取下载直链。
    ''' 失败时抛出异常。
    ''' </summary>
    Public Function BedrockGetDownloadUrl(UpdateId As String) As String
        If UpdateId Is Nothing OrElse UpdateId.Length <> 36 Then Throw New ArgumentException("Update ID 格式不正确：" & If(UpdateId, "Nothing"))
        Dim Body As String =
            "<Envelope xmlns=""http://www.w3.org/2003/05/soap-envelope"" xmlns:a=""http://www.w3.org/2005/08/addressing"" xmlns:u=""http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd"">" &
            "<Header><a:Action mustUnderstand=""1"">http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService/GetExtendedUpdateInfo2</a:Action>" &
            $"<a:To mustUnderstand=""1"">{Fe3Secured}</a:To>" &
            "<Security mustUnderstand=""1"" xmlns=""http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd"">" &
            "<WindowsUpdateTicketsToken xmlns=""http://schemas.microsoft.com/msus/2014/10/WindowsUpdateAuthorization"" u:id=""ClientMSA""></WindowsUpdateTicketsToken></Security></Header>" &
            "<Body><GetExtendedUpdateInfo2 xmlns=""http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService"">" &
            $"<updateIDs><UpdateIdentity><UpdateID>{UpdateId}</UpdateID><RevisionNumber>1</RevisionNumber></UpdateIdentity></updateIDs>" &
            "<infoTypes><XmlUpdateFragmentType>FileUrl</XmlUpdateFragmentType><XmlUpdateFragmentType>FileDecryption</XmlUpdateFragmentType></infoTypes>" &
            "<deviceAttributes>FlightRing=RP;</deviceAttributes></GetExtendedUpdateInfo2></Body></Envelope>"
        Dim Result As String = ""
        For Attempt = 1 To 3
            Try
                Result = NetRequestByClient(Fe3Secured, HttpMethod.Post, Body, ContentType:="application/soap+xml; charset=utf-8", Accept:="*/*", Timeout:=45000, MakeLog:=False)
                Exit For
            Catch ex As Exception
                If Attempt = 3 Then Throw New WebException("获取基岩版下载直链失败（Update ID：" & UpdateId & "）", ex)
                Thread.Sleep(500)
            End Try
        Next
        '从 FileLocation 中选取包直链（URL 最长的是完整包，较短的是 BlockMap）
        Dim Urls As New List(Of String)
        Dim Index As Integer = 0
        While True
            Dim StartPos = Result.IndexOf("<Url>", Index)
            If StartPos < 0 Then Exit While
            Dim EndPos = Result.IndexOf("</Url>", StartPos)
            If EndPos < 0 Then Exit While
            Urls.Add(Result.Substring(StartPos + 5, EndPos - StartPos - 5).Replace("&amp;", "&"))
            Index = EndPos + 6
        End While
        If Not Urls.Any Then Throw New WebException("该版本的 Update ID 已失效，无法获取下载直链（Update ID：" & UpdateId & "）")
        Return BedrockFixDownloadUrl(Urls.OrderByDescending(Function(u) u.Length).First())
    End Function

#End Region

#Region "下载与安装"

    ''' <summary>
    ''' 当前系统对应的最佳架构。
    ''' </summary>
    Public Function BedrockBestArch() As String
        If Environment.Is64BitOperatingSystem Then Return "x64"
        'ARM64 系统也可能运行于模拟，保守返回 x86（x86 包在 x86/x64/ARM 上均可通过模拟安装运行）
        Return "x86"
    End Function

    ''' <summary>
    ''' 下载指定版本的基岩版安装包到本地并返回文件路径。
    ''' UWP 版为 .appx（Update ID 换直链），GDK 版为 .msixvc（mcappx 直链）。
    ''' 必须在工作线程调用。
    ''' </summary>
    Public Function BedrockDownload(Entry As BedrockVersionEntry, Optional Arch As String = Nothing, Optional LoaderToSyncProgress As LoaderBase = Nothing) As String
        If Arch Is Nothing Then Arch = BedrockBestArch()
        Dim UpdateIdOrUrl = Entry.GetUpdateId(Arch)
        If UpdateIdOrUrl Is Nothing Then Throw New Exception($"该版本不提供 {Arch} 架构的安装包")
        Dim IsGdk As Boolean = UpdateIdOrUrl.StartsWithF("http")
        Dim Url As String = BedrockFixDownloadUrl(If(IsGdk, UpdateIdOrUrl, BedrockGetDownloadUrl(UpdateIdOrUrl)))
        Directory.CreateDirectory(BedrockPackageFolder(Entry))
        Dim FileName As String = $"Minecraft-{Entry.Version}-{Arch}.{If(IsGdk, "msixvc", "appx")}"
        Dim LocalPath As String = BedrockPackageFolder(Entry) & FileName
        Logger.Info($"[Bedrock] 开始下载基岩版 {Entry.Version}（{Arch}，{If(IsGdk, "GDK", "UWP")}）：{Url}")
        '通过 FileChecker 让下载引擎自动进行 MD5 校验
        Dim Expected = Entry.GetMd5(Arch)
        Dim Checker As FileChecker = If(Expected = "", New FileChecker, New FileChecker With {.Hash = Expected})
        NetDownloadByLoader({Url}, LocalPath, LoaderToSyncProgress, Checker)
        If Not File.Exists(LocalPath) Then Throw New WebException("基岩版安装包下载失败：文件未生成")
        Return LocalPath
    End Function

    ''' <summary>
    ''' 使用 PowerShell 的 Add-AppxPackage 安装基岩版。
    ''' 带 -ForceUpdateFromAnyVersion，允许覆盖同版本重装与降级（否则会报 0x80073CFB）。
    ''' 必须在工作线程调用，可能耗时较长。
    ''' </summary>
    Public Sub BedrockInstallAppx(Path As String)
        If Not File.Exists(Path) Then Throw New FileNotFoundException("安装包不存在", Path)
        Logger.Info($"[Bedrock] 开始安装：{Path}")
        '先让 PowerShell 把控制台输出切到 UTF-8，避免中文错误信息变成乱码
        Dim Command As String =
            "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false); " &
            $"Add-AppxPackage -Path '{Path}' -ForceUpdateFromAnyVersion; " &
            "exit $LASTEXITCODE"
        Dim Psi As New ProcessStartInfo With {
            .FileName = "powershell.exe",
            .Arguments = $"-NoProfile -NonInteractive -Command ""{Command}""",
            .UseShellExecute = False,
            .CreateNoWindow = True,
            .RedirectStandardOutput = True,
            .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8,
            .StandardErrorEncoding = Encoding.UTF8
        }
        Using P = StartProcess(Psi)
            Dim OutputTask = P.StandardOutput.ReadToEndAsync()
            Dim ErrorTask = P.StandardError.ReadToEndAsync()
            If Not P.WaitForExit(600000) Then '最长等待 10 分钟（1.7 GB 的 MSIXVC 安装本身就要一两分钟）
                Try : P.Kill() : Catch : End Try
                Throw New TimeoutException("基岩版安装超时（10 分钟）")
            End If
            Dim Output As String = OutputTask.Result & vbCrLf & ErrorTask.Result
            If P.ExitCode <> 0 Then
                Throw New Exception("基岩版安装失败：" & Output.Trim())
            End If
            Logger.Info("[Bedrock] 安装完成" & If(Output.Trim() = "", "", "：" & Output.Trim()))
        End Using
    End Sub

#End Region

#Region "版本目录解包安装"

    ''' <summary>
    ''' 把安装包解压到指定版本自己的目录（如 D:\mc\.minecraft\versions\基岩版 1.21.114\bedrock\game\）。
    ''' .appx/.msix/.zip 直接按 ZIP 解压；.msixvc 尝试调用本机可用的解包工具。
    ''' 返回 True 表示已得到含 AppxManifest.xml 的解包目录。必须在工作线程调用。
    ''' </summary>
    Public Function BedrockUnpackPackage(PackagePath As String, TargetFolder As String) As Boolean
        If Not FileUtils.Exists(PackagePath) Then Return False
        Dim Ext As String = IO.Path.GetExtension(PackagePath).ToLowerInvariant()
        Dim Temp As String = PathUtils.AddSlashSuffix(TargetFolder).TrimEnd("\"c) & "_unpack_tmp"
        Try
            If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
            Directory.CreateDirectory(Temp)
            Select Case Ext
                Case ".appx", ".msix", ".zip", ".appxbundle", ".msixbundle"
                    IO.Compression.ZipFile.ExtractToDirectory(PackagePath, Temp)
                Case ".msixvc"
                    If Not BedrockUnpackMsixvc(PackagePath, Temp) Then Return False
                Case Else
                    Return False
            End Select
            '有些包内多套了一层根目录，剥掉后把游戏本体放到版本目录的 game 下
            Dim Root As String = Temp
            If Not BedrockGdkLooksUnpacked(Root) Then
                For Each SubDir In Directory.GetDirectories(Temp)
                    If BedrockGdkLooksUnpacked(SubDir) Then
                        Root = SubDir
                        Exit For
                    End If
                Next
            End If
            If Not BedrockGdkLooksUnpacked(Root) Then Return False
            Directory.CreateDirectory(TargetFolder)
            For Each FilePath In Directory.GetFiles(Root)
                Dim Dest = PathUtils.AddSlashSuffix(TargetFolder) & IO.Path.GetFileName(FilePath)
                IO.File.Copy(FilePath, Dest, True)
            Next
            For Each SubDir In Directory.GetDirectories(Root)
                Dim Dest = PathUtils.AddSlashSuffix(TargetFolder) & IO.Path.GetFileName(SubDir.TrimEnd("\"c))
                BedrockCopyFolder(SubDir, Dest)
            Next
            Logger.Info($"[Bedrock] 已把安装包解压到版本目录：{TargetFolder}")
            Return True
        Catch ex As Exception
            Logger.Warn(ex, "解压基岩版安装包失败：" & PackagePath)
            Return False
        Finally
            Try
                If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
            Catch
            End Try
        End Try
    End Function

    ''' <summary>MSIXVC 不是标准 ZIP，若本机装有可用的解包工具则调用它解压。</summary>
    Private Function BedrockUnpackMsixvc(PackagePath As String, TargetFolder As String) As Boolean
        Dim Candidates As New List(Of String)
        For Each Name In {"7z.exe", "MsixvcTool.exe", "wdapp.exe"}
            Try
                Candidates.Add(IO.Path.Combine(IO.Path.GetDirectoryName(PathExe), Name))
            Catch
            End Try
            Candidates.Add("C:\Program Files\7-Zip\" & Name)
            Candidates.Add("C:\Program Files (x86)\7-Zip\" & Name)
        Next
        For Each Tool In Candidates.Distinct()
            If Not FileUtils.Exists(Tool) Then Continue For
            Dim FileName As String = IO.Path.GetFileName(Tool).ToLowerInvariant()
            Dim Args As String = ""
            If FileName = "7z.exe" Then
                Args = $"x -y -o""{TargetFolder}"" ""{PackagePath}"""
            ElseIf FileName = "wdapp.exe" Then
                Args = $"/unpack ""{PackagePath}"" ""{TargetFolder}"""
            Else
                Args = $"unpack ""{PackagePath}"" ""{TargetFolder}"""
            End If
            Try
                Dim Output As String = ""
                Dim Code As Integer = RunPowerShellScript(
                    "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false); " &
                    "$p = Start-Process -FilePath '" & Tool.Replace("'", "''") & "' -ArgumentList '" & Args.Replace("'", "''") &
                    "' -Wait -NoNewWindow -PassThru; exit $p.ExitCode", 600000, Output)
                If Code = 0 AndAlso BedrockGdkLooksUnpacked(TargetFolder) Then Return True
            Catch ex As Exception
                Logger.Warn(ex, "调用解包工具失败：" & Tool)
            End Try
        Next
        Return False
    End Function

    ''' <summary>检查版本目录是否已经解压出游戏本体。</summary>
    Public Function BedrockGameUnpacked(Folder As String) As Boolean
        Return BedrockGdkLooksUnpacked(PathUtils.AddSlashSuffix(Folder) & "bedrock\game\")
    End Function

    ''' <summary>
    ''' 优先把安装包解压到该版本自己的 bedrock\game\ 目录并就地注册（避免多版本互相覆盖、避免系统全局安装）；
    ''' 无解包条件（例如 .msixvc 且本机没有解包工具，或未开开发者模式）时退回系统部署器安装。
    ''' 必须在工作线程调用。返回 "unpacked" 或 "system"。
    ''' </summary>
    Public Function BedrockInstallLocalPackage(Entry As BedrockVersionEntry, PackagePath As String, IsGdk As Boolean) As String
        Dim GameFolder As String = BedrockGameFolder(Entry)
        Try
            If BedrockUnpackPackage(PackagePath, GameFolder) Then
                If BedrockDevModeEnabled() Then
                    Dim Pkg = BedrockGdkRegisterFolder(GameFolder)
                    Logger.Info($"[Bedrock] 版本目录就地安装完成：{Pkg.Display}（{GameFolder}）")
                    Return "unpacked"
                End If
                Logger.Info("[Bedrock] 已解压到版本目录，但未开开发者模式，改为系统安装以便正常启动")
            End If
        Catch ex As Exception
            Logger.Warn(ex, "版本目录就地安装失败，改为系统安装")
        End Try
        If IsGdk Then
            BedrockInstallGdkPackage(PackagePath)
        Else
            BedrockInstallAppx(PackagePath)
        End If
        Return "system"
    End Function

#End Region

#Region "公共下载安装流程"

    ''' <summary>正在下载安装的版本号（跨页面共享防重复），Nothing 表示空闲。</summary>
    Public InstallingBedrockVersion As String = Nothing

    ''' <summary>
    ''' 下载并安装指定基岩版版本。必须在工作线程调用。
    ''' 下载与安装会作为任务出现在右下角的下载列表中。
    ''' 防重复：若有任务进行中则提示并返回 False。
    ''' </summary>
    Public Function BedrockDownloadAndInstall(Entry As BedrockVersionEntry) As Boolean
        If InstallingBedrockVersion IsNot Nothing Then
            Hint($"正在下载安装基岩版 {InstallingBedrockVersion}，请稍候……", HintType.Blue)
            Return False
        End If
        'GDK 版：本机已经装了就先用起来，不必白下 1.7 GB
        If Entry.BuildType = "GDK" Then
            Dim Existing As BedrockGdkPackage = Nothing
            Try
                Existing = BedrockGdkFindPackage(If(Entry.Type = "Release", "retail", "preview"))
            Catch ex As Exception
                Logger.Warn(ex, "查询已安装 GDK 版失败")
            End Try
            If Existing IsNot Nothing Then
                Dim Choice As Integer = 0
                RunInUiWait(
                    Sub()
                        Choice = MyMsgBox($"本机已经安装了 GDK 版基岩版 {Existing.Version}，可以直接启动，不需要再下载。" & vbCrLf & vbCrLf &
                                          $"仍然要下载 {Entry.Version} 的安装包吗？", "基岩版 GDK", "直接启动", "仍然下载", "取消")
                    End Sub)
                If Choice = 1 Then
                    BedrockGdkLaunchPkg(Existing)
                    Return False
                End If
                If Choice <> 2 Then Return False
            End If
        End If
        InstallingBedrockVersion = Entry.Version
        Try
            Dim Arch = BedrockBestArch()
            If Entry.GetUpdateId(Arch) Is Nothing Then Arch = Entry.Variations.Keys.First()
            Dim IsGdk As Boolean = Entry.BuildType = "GDK"
            Dim UpdateIdOrUrl As String = Entry.GetUpdateId(Arch)
            Dim IsUrl As Boolean = UpdateIdOrUrl.StartsWithF("http")
            Hint($"正在获取基岩版 {Entry.Version} 的下载直链……", HintType.Blue)
            Dim Url As String = BedrockFixDownloadUrl(If(IsUrl, UpdateIdOrUrl, BedrockGetDownloadUrl(UpdateIdOrUrl)))
            Directory.CreateDirectory(BedrockPackageFolder(Entry))
            Dim LocalPath As String = BedrockPackageFolder(Entry) & $"Minecraft-{Entry.Version}-{Arch}.{If(IsGdk, "msixvc", "appx")}"
            Dim Expected As String = Entry.GetMd5(Arch)
            Dim Checker As FileChecker = If(Expected = "", New FileChecker, New FileChecker With {.Hash = Expected})

            '构建任务：下载 + 安装，加入任务栏后右下角会显示进度
            Dim SubLoaders As New List(Of LoaderBase) From {
                New LoaderDownload("下载基岩版安装包 " & Entry.Version,
                                   New List(Of NetFile) From {New NetFile({Url}, LocalPath, Checker)}) With {.ProgressWeight = 20}
            }
            Dim InstallMode As String = "system"
            Dim InstallWorker As New RedoableWorker(
                Sub(c, p)
                    p.Set(0.1)
                    InstallMode = BedrockInstallLocalPackage(Entry, LocalPath, IsGdk)
                    p.Set(0.95)
                End Sub)
            SubLoaders.Add(New LoaderWorker("安装基岩版 " & Entry.Version, InstallWorker) With {.ProgressWeight = 5})
            Dim Loader As New LoaderCombo(Of String)("安装基岩版 " & Entry.Version, SubLoaders)
            Loader.Start(Entry.Version)
            LoaderTaskbarAdd(Loader)
            FrmMain.BtnExtraDownload.ShowRefresh()
            Loader.WaitForExit()

            '写入版本记录：与 Java 版一样放在 versions\版本名\ 下
            BedrockInstanceWrite(Entry, Arch, LocalPath, InstallMode)

            If IsGdk Then
                '安装已经在任务里完成，这里只补运行依赖并提示
                Hint($"GDK 版 {Entry.Version} 安装完成，正在检查运行依赖……", HintType.Green)
                Dim DepReady As Boolean = BedrockEnsureGamingServices()
                Dim Installed As BedrockGdkPackage = Nothing
                Try
                    Installed = BedrockGdkFindPackage(If(Entry.Type = "Release", "retail", "preview"))
                Catch ex As Exception
                    Logger.Warn(ex, "查询 GDK 版安装结果失败")
                End Try
                RunInUiWait(
                    Sub()
                        Dim DepText As String = If(DepReady,
                            "运行所需的 Gaming Services 依赖已就绪。",
                            "Gaming Services 依赖没有自动装好，已打开微软商店页面，请手动装一次。")
                        Dim VerText As String = If(Installed Is Nothing, Entry.Version, Installed.Version)
                        MyMsgBox($"GDK 版 {VerText} 已下载并安装完成。" & vbCrLf & vbCrLf & DepText & vbCrLf & vbCrLf &
                                 "已添加到版本列表，可以直接在启动页点「启动游戏」。", "GDK 版基岩版", "完成")
                    End Sub)
                Return True
            End If

            Hint($"基岩版 {Entry.Version} 安装完成！已添加到版本列表，可在启动页选择并启动。", HintType.Green)
            Return True
        Catch ex As Exception
            Logger.Error(ex, "下载或安装基岩版失败")
            Hint("下载或安装失败：" & ex.Message, HintType.Red)
            Return False
        Finally
            InstallingBedrockVersion = Nothing
        End Try
    End Function

#End Region

#Region "版本目录"

    ''' <summary>
    ''' 将基岩版的日期文本转换为 ISO 时间，失败时返回当前时间。
    ''' </summary>
    Private Function BedrockIsoTime(Raw As String) As String
        Dim Time As Date
        If Date.TryParse(Raw, Time) Then Return Time.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'")
        Return Date.Now.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'")
    End Function

    ''' <summary>
    ''' 在 versions\版本名\ 下创建与 Java 版结构一致的版本记录，使基岩版出现在版本列表中。
    ''' 该记录只是一个标记，游戏本体由系统 Appx 提供。必须在工作线程调用。
    ''' </summary>
    Public Sub BedrockInstanceWrite(Entry As BedrockVersionEntry, Arch As String, PkgPath As String, Optional InstallMode As String = "system")
        Dim Folder As String = BedrockInstanceFolder(Entry)
        Directory.CreateDirectory(Folder)
        Directory.CreateDirectory(Folder & "TYW Launcher\")
        Dim PkgRelative As String = ""
        If PkgPath IsNot Nothing AndAlso PkgPath.StartsWithF(Folder) Then PkgRelative = PkgPath.Substring(Folder.Length).Replace("/"c, "\"c)
        Dim Json As New JObject From {
            {"id", BedrockInstanceName(Entry)},
            {"type", "release"},
            {"mainClass", "net.minecraft.client.main.Main"},
            {"minimumLauncherVersion", 21},
            {"releaseTime", BedrockIsoTime(Entry.ReleaseDate)},
            {"time", BedrockIsoTime(Entry.ReleaseDate)},
            {"assets", "legacy"},
            {"assetIndex", New JObject From {{"id", "legacy"}, {"url", ""}, {"sha1", ""}, {"size", 0}, {"totalSize", 0}}},
            {"downloads", New JObject},
            {"libraries", New JArray},
            {"arguments", New JObject From {{"game", New JArray}, {"jvm", New JArray}}},
            {"bedrock", True},
            {"bedrockChannel", If(Entry.Type = "Release", "retail", "preview")},
            {"bedrockVersion", Entry.Version},
            {"bedrockBuildType", If(Entry.BuildType = "", "UWP", Entry.BuildType)},
            {"bedrockArch", Arch},
            {"bedrockPackage", PkgRelative},
            {"bedrockInstallMode", If(InstallMode = "", "system", InstallMode)}
        }
        Dim JsonPath As String = Folder & BedrockInstanceName(Entry) & ".json"
        Try
            File.WriteAllText(JsonPath, Json.ToString(), Encoding.UTF8)
        Catch ex As Exception
            Throw New Exception($"写入基岩版版本记录失败（{JsonPath}）", ex)
        End Try
        Logger.Info($"[Bedrock] 已写入基岩版版本记录：{JsonPath}")
    End Sub

#End Region

#Region "已安装检测与启动"

    ''' <summary>
    ''' 比较两个 "." 分隔的版本号大小。
    ''' 返回正数表示 A 更新，负数表示 B 更新，0 表示相同。
    ''' </summary>
    Public Function BedrockVersionCompare(A As String, B As String) As Integer
        If A = B Then Return 0
        Dim Pa = A.Split("."c), Pb = B.Split("."c)
        For i As Integer = 0 To Math.Max(Pa.Length, Pb.Length) - 1
            Dim Va As Long = If(i < Pa.Length, Val(Pa(i)), 0)
            Dim Vb As Long = If(i < Pb.Length, Val(Pb(i)), 0)
            If Va <> Vb Then Return If(Va > Vb, 1, -1)
        Next
        Return 0
    End Function

    ''' <summary>
    ''' 查询已安装的基岩版版本号，未安装则返回 Nothing。
    ''' 必须在工作线程调用。
    ''' </summary>
    Public Function BedrockGetInstalled(Preview As Boolean) As String
        Dim PfnName As String = If(Preview, PfnPreview, PfnRetail).Split("_"c)(0)
        Dim Psi As New ProcessStartInfo With {
            .FileName = "powershell.exe",
            .Arguments = $"-NoProfile -NonInteractive -Command ""(Get-AppxPackage -Name '{PfnName}').Version""",
            .UseShellExecute = False,
            .CreateNoWindow = True,
            .RedirectStandardOutput = True,
            .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8
        }
        Try
            Using P = StartProcess(Psi)
                If Not P.WaitForExit(15000) Then
                    Try : P.Kill() : Catch : End Try
                    Return Nothing
                End If
                Dim Result As String = P.StandardOutput.ReadToEnd().Trim()
                If Result = "" OrElse Not Result.Contains("."c) Then Return Nothing
                Return Result
            End Using
        Catch ex As Exception
            Logger.Error(ex, "查询已安装基岩版失败")
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' 启动基岩版。
    ''' </summary>
    Public Sub BedrockLaunch(Preview As Boolean)
        Dim Pfn As String = If(Preview, PfnPreview, PfnRetail)
        Logger.Info("[Bedrock] 启动基岩版（" & If(Preview, "预览版", "正式版") & "）")
        StartProcess("explorer.exe", $"shell:AppsFolder\{Pfn}!App")
    End Sub

#End Region

#Region "资源包与行为包"

    ''' <summary>
    ''' 基岩版的一个资源包 / 行为包条目。
    ''' </summary>
    Public Class BedrockPackInfo
        Public Name As String = ""
        Public Description As String = ""
        Public Version As String = ""
        Public Uuid As String = ""
        Public Size As Long = 0
        ''' <summary>包所在路径（文件夹，或未解压的 .mcpack 文件）。</summary>
        Public Path As String = ""
        Public IsBehavior As Boolean = False
        Public IsFile As Boolean = False
    End Class

    ''' <summary>
    ''' 基岩版游戏的 com.mojang 目录。
    ''' UWP 版位于 %LOCALAPPDATA%\Packages\包家族名\LocalState\games\com.mojang，
    ''' GDK 版位于 %APPDATA%\Minecraft Bedrock\Users\Shared\games\com.mojang。
    ''' 优先返回实际存在的那个；都不存在时返回该渠道的默认位置。
    ''' </summary>
    Public Function BedrockMojangFolder(Preview As Boolean, BuildType As String) As String
        Dim UwpPath As String = PathUtils.AddSlashSuffix(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) &
                                "Packages\" & If(Preview, PfnPreview, PfnRetail) & "\LocalState\games\com.mojang\"
        Dim GdkPath As String = PathUtils.AddSlashSuffix(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) &
                                "Minecraft Bedrock\Users\Shared\games\com.mojang\"
        If BuildType = "GDK" Then
            If DirectoryUtils.Exists(GdkPath) Then Return GdkPath
        Else
            If DirectoryUtils.Exists(UwpPath) Then Return UwpPath
        End If
        If DirectoryUtils.Exists(GdkPath) Then Return GdkPath
        Return UwpPath
    End Function

    ''' <summary>
    ''' 资源包 / 行为包的存放目录。
    ''' </summary>
    Public Function BedrockPackFolder(Preview As Boolean, BuildType As String, IsBehavior As Boolean) As String
        Return BedrockMojangFolder(Preview, BuildType) & If(IsBehavior, "behavior_packs\", "resource_packs\")
    End Function

    Private Function ReadPackManifest(Folder As String) As JObject
        Dim ManifestPath As String = PathUtils.AddSlashSuffix(Folder) & "manifest.json"
        If Not FileUtils.Exists(ManifestPath) Then Return Nothing
        Try
            Return JObject.Parse(IO.File.ReadAllText(ManifestPath, Encoding.UTF8))
        Catch ex As Exception
            Logger.Warn(ex, "读取基岩版包清单失败：" & ManifestPath)
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' 解析 manifest.json 中的显示名、版本、描述，并根据模块类型判断是资源包还是行为包。
    ''' </summary>
    Private Function ParsePackManifest(Folder As String, ByRef IsBehavior As Boolean) As BedrockPackInfo
        Dim Info As New BedrockPackInfo With {.Path = Folder}
        Dim Json = ReadPackManifest(Folder)
        If Json Is Nothing Then
            Info.Name = Path.GetFileName(Folder.TrimEnd("\"c))
            Info.Description = "缺少 manifest.json，可能不是有效的基岩版包"
            Return Info
        End If
        Dim Header = TryCast(Json("header"), JObject)
        If Header IsNot Nothing Then
            Info.Name = If(Header("name")?.ToString(), "")
            Info.Description = If(Header("description")?.ToString(), "")
            Info.Uuid = If(Header("uuid")?.ToString(), "")
            Dim Ver = TryCast(Header("version"), JArray)
            If Ver IsNot Nothing Then Info.Version = String.Join(".", Ver.Select(Function(v) v.ToString()))
        End If
        If String.IsNullOrEmpty(Info.Name) Then Info.Name = Path.GetFileName(Folder.TrimEnd("\"c))
        '根据模块类型判断是资源包还是行为包
        Dim Modules = TryCast(Json("modules"), JArray)
        If Modules IsNot Nothing Then
            For Each ModToken In Modules
                Dim ModType As String = If(ModToken("type")?.ToString(), "").ToLower
                If ModType.Contains("resource") Then
                    IsBehavior = False
                    Exit For
                ElseIf ModType.Contains("data") OrElse ModType.Contains("behavior") Then
                    IsBehavior = True
                    Exit For
                End If
            Next
        End If
        Return Info
    End Function

    ''' <summary>
    ''' 列出已安装的资源包或行为包。
    ''' </summary>
    Public Function BedrockPackList(Preview As Boolean, BuildType As String, IsBehavior As Boolean) As List(Of BedrockPackInfo)
        Dim Result As New List(Of BedrockPackInfo)
        Dim Folder As String = BedrockPackFolder(Preview, BuildType, IsBehavior)
        If Not DirectoryUtils.Exists(Folder) Then Return Result
        '已解压的包文件夹
        For Each SubDir In Directory.GetDirectories(Folder)
            Try
                Dim PackIsBehavior As Boolean = IsBehavior
                Dim Info = ParsePackManifest(SubDir, PackIsBehavior)
                Info.IsBehavior = IsBehavior
                Info.Size = BedrockFolderSize(SubDir)
                Result.Add(Info)
            Catch ex As Exception
                Logger.Warn(ex, "读取基岩版包失败：" & SubDir)
            End Try
        Next
        '未解压、直接塞进目录的 .mcpack
        For Each PkgFile In Directory.GetFiles(Folder, "*.mcpack")
            Result.Add(New BedrockPackInfo With {
                .Name = Path.GetFileName(PkgFile).Replace(".mcpack", ""),
                .Description = "未解压的 .mcpack 文件",
                .Path = PkgFile, .IsFile = True, .IsBehavior = IsBehavior,
                .Size = New FileInfo(PkgFile).Length})
        Next
        Return Result.OrderBy(Function(pk) pk.Name).ToList()
    End Function

    Private Function BedrockFolderSize(Folder As String) As Long
        Try
            Return Directory.GetFiles(Folder, "*", SearchOption.AllDirectories).Sum(Function(f) New FileInfo(f).Length)
        Catch
            Return 0
        End Try
    End Function

    Private Sub BedrockCopyFolder(Source As String, Dest As String)
        Directory.CreateDirectory(Dest)
        For Each SourceFile In Directory.GetFiles(Source)
            IO.File.Copy(SourceFile, PathUtils.AddSlashSuffix(Dest) & Path.GetFileName(SourceFile), True)
        Next
        For Each SubDir In Directory.GetDirectories(Source)
            BedrockCopyFolder(SubDir, PathUtils.AddSlashSuffix(Dest) & Path.GetFileName(SubDir.TrimEnd("\"c)))
        Next
    End Sub

    ''' <summary>
    ''' 递归找出所有含 manifest.json 的目录（最多向下两层），即一个独立的包。
    ''' </summary>
    Private Sub FindPackRoots(Folder As String, Roots As List(Of String), Optional Depth As Integer = 0)
        If FileUtils.Exists(PathUtils.AddSlashSuffix(Folder) & "manifest.json") Then
            Roots.Add(Folder)
            Return
        End If
        If Depth >= 2 Then Return
        For Each SubDir In Directory.GetDirectories(Folder)
            FindPackRoots(SubDir, Roots, Depth + 1)
        Next
    End Sub

    ''' <summary>
    ''' 导入 .mcpack / .mcaddon / .zip。自动按 manifest 判断放到资源包还是行为包目录。
    ''' 必须在工作线程调用。返回 (成功数, 失败数)。
    ''' </summary>
    Public Function BedrockPackImport(Files As IEnumerable(Of String), Preview As Boolean, BuildType As String) As (Imported As Integer, Failed As Integer)
        Dim Imported As Integer = 0, Failed As Integer = 0
        Dim Temp As String = PathTemp & "BedrockPackTemp\"
        For Each PkgPath In Files
            Try
                If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Directory.CreateDirectory(Temp)
                FileUtils.ExtractToDirectory(PkgPath, Temp)
                Dim Roots As New List(Of String)
                FindPackRoots(Temp.TrimEnd("\"c), Roots)
                If Not Roots.Any Then Throw New Exception("压缩包内没有找到 manifest.json，不是有效的基岩版资源包 / 行为包")
                For Each Root In Roots
                    Dim PackIsBehavior As Boolean = False
                    Dim Info = ParsePackManifest(Root, PackIsBehavior)
                    Dim TargetDir As String = BedrockPackFolder(Preview, BuildType, PackIsBehavior)
                    Directory.CreateDirectory(TargetDir)
                    '目标文件夹名用清单里的名字，重名时追加序号
                    Dim BaseName As String = Info.Name
                    For Each InvalidChar As Char In Path.GetInvalidFileNameChars()
                        BaseName = BaseName.Replace(InvalidChar, "_"c)
                    Next
                    If BaseName.Trim = "" Then BaseName = Path.GetFileName(Root.TrimEnd("\"c))
                    Dim Target As String = PathUtils.AddSlashSuffix(TargetDir) & BaseName
                    Dim Index As Integer = 2
                    While DirectoryUtils.Exists(Target)
                        Target = PathUtils.AddSlashSuffix(TargetDir) & BaseName & "_" & Index
                        Index += 1
                    End While
                    BedrockCopyFolder(Root, Target)
                    Imported += 1
                    Logger.Info($"[Bedrock] 已导入{If(PackIsBehavior, "行为包", "资源包")}：{Info.Name} → {Target}")
                Next
            Catch ex As Exception
                Failed += 1
                Logger.Error(ex, "导入基岩版包失败：" & PkgPath)
            Finally
                Try
                    If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Catch
                End Try
            End Try
        Next
        Return (Imported, Failed)
    End Function

    ''' <summary>
    ''' 删除一个已安装的包。
    ''' </summary>
    Public Sub BedrockPackDelete(Info As BedrockPackInfo)
        If Info.IsFile Then
            IO.File.Delete(Info.Path)
        Else
            Directory.Delete(Info.Path, True)
        End If
    End Sub

#End Region

#Region "GDK 依赖"

    ''' <summary>
    ''' 查询已安装的 Gaming Services 版本，未安装返回空字符串。必须在工作线程调用。
    ''' </summary>
    Public Function BedrockGamingServicesVersion() As String
        Try
            Return RunPowerShellRead("(Get-AppxPackage -Name 'Microsoft.GamingServices').Version")
        Catch ex As Exception
            Logger.Warn(ex, "查询 Gaming Services 失败")
            Return ""
        End Try
    End Function

    Private Function RunPowerShellRead(Command As String, Optional TimeoutMs As Integer = 15000) As String
        Dim Psi As New ProcessStartInfo With {
            .FileName = "powershell.exe",
            .Arguments = $"-NoProfile -NonInteractive -Command ""{Command}""",
            .UseShellExecute = False,
            .CreateNoWindow = True,
            .RedirectStandardOutput = True,
            .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8
        }
        Using P = StartProcess(Psi)
            If Not P.WaitForExit(TimeoutMs) Then
                Try : P.Kill() : Catch : End Try
                Return ""
            End If
            Return P.StandardOutput.ReadToEnd().Trim()
        End Using
    End Function

    ''' <summary>
    ''' 确保 Gaming Services 已安装：缺失时全自动安装（winget 多个源轮试），
    ''' 下载与安装过程作为任务显示在右下角的任务列表里，不需要用户手动去商店点安装。
    ''' 必须在工作线程调用。返回是否已就绪。
    ''' </summary>
    Public Function BedrockEnsureGamingServices() As Boolean
        If BedrockGamingServicesVersion() <> "" Then Return True
        Logger.Info("[Bedrock] 未找到 Gaming Services，开始自动安装依赖")
        Dim Ready As Boolean = False
        Dim Worker As New RedoableWorker(
            Sub(c, p)
                Ready = InstallGamingServices(Sub(Value) p.Set(Value))
                p.Set(1)
            End Sub)
        Dim Loader As New LoaderCombo(Of Boolean)("安装 GDK 依赖 Gaming Services",
            New List(Of LoaderBase) From {New LoaderWorker("安装 GDK 依赖 Gaming Services", Worker)})
        Loader.Start(True)
        LoaderTaskbarAdd(Loader)
        Try
            FrmMain.BtnExtraDownload.ShowRefresh()
        Catch
        End Try
        Loader.WaitForExit()
        If Ready Then
            Hint("GDK 依赖 Gaming Services 已安装完成", HintType.Green)
        Else
            Hint("Gaming Services 未能自动安装，详见日志", HintType.Red)
        End If
        Return Ready
    End Function

    ''' <summary>
    ''' 自动安装 Gaming Services：依次尝试 winget 的 msstore 源与 winget 源，
    ''' 失败后尝试用 PowerShell 直接注册商店包，全部失败才退回到打开商店页面。
    ''' Report 用于回报进度（0~1），由调用方接到任务栏进度上。
    ''' </summary>
    Private Function InstallGamingServices(Report As Action(Of Double)) As Boolean
        Dim Attempts As New List(Of String) From {
            "install --id 9MWPM2CQNLHN --source msstore --accept-package-agreements --accept-source-agreements --disable-interactivity",
            "install --id 9MWPM2CQNLHN --source msstore --accept-package-agreements --accept-source-agreements --disable-interactivity --force",
            "install --id Microsoft.GamingServices --source winget --accept-package-agreements --accept-source-agreements --disable-interactivity"
        }
        Dim HasWinget As Boolean = WingetAvailable()
        If HasWinget Then
            Dim Slice As Double = 0.85 / Attempts.Count
            For i = 0 To Attempts.Count - 1
                Dim Base As Double = Slice * i
                Report(Base + 0.01)
                Dim Code As Integer = RunWinget(Attempts(i), Sub(Ratio) Report(Base + Slice * Ratio))
                'winget 返回 0 不代表包一定装好（商店包有时异步），统一以实际注册结果为准
                If WaitGamingServices(20) Then
                    Logger.Info($"[Bedrock] Gaming Services 安装成功（第 {i + 1} 次尝试，退出码 {Code}）")
                    Return True
                End If
                Logger.Warn($"[Bedrock] Gaming Services 第 {i + 1} 次尝试未成功（退出码 {Code}）")
            Next
        Else
            Logger.Warn("[Bedrock] 未找到 winget，跳过 winget 安装")
        End If
        '兜底：用 PowerShell 走一遍商店安装接口（部分系统上 winget 没有 msstore 源）
        Try
            Report(0.9)
            Logger.Info("[Bedrock] 尝试通过 PowerShell 注册 Gaming Services")
            RunPowerShellRead("$ErrorActionPreference='Stop'; Add-AppxPackage -Register (Get-ChildItem ""$env:ProgramFiles\WindowsApps"" -Filter 'Microsoft.GamingServices*' -ErrorAction SilentlyContinue | Select-Object -First 1).FullName -DisableDevelopmentMode -ErrorAction SilentlyContinue")
            If WaitGamingServices(10) Then Return True
        Catch ex As Exception
            Logger.Warn(ex, "PowerShell 注册 Gaming Services 失败")
        End Try
        Report(1)
        '实在装不上才打开商店页面，避免完全无法启动
        Logger.Warn("[Bedrock] Gaming Services 自动安装全部失败，打开商店页面")
        StartProcess("explorer.exe", "ms-windows-store://pdp/?ProductId=9MWPM2CQNLHN")
        Return False
    End Function

    ''' <summary>轮询等待 Gaming Services 注册完成。</summary>
    Private Function WaitGamingServices(Seconds As Integer) As Boolean
        For i = 1 To Seconds
            Thread.Sleep(1000)
            If BedrockGamingServicesVersion() <> "" Then Return True
        Next
        Return False
    End Function

    ''' <summary>winget 是否可用。</summary>
    Private Function WingetAvailable() As Boolean
        Try
            Dim Output As String = RunProcessRead("winget", "--version", 30000)
            Return Output.Trim() <> "" AndAlso Not Output.Contains("无法将") AndAlso
                   Not Output.Contains("not recognized") AndAlso Not Output.Contains("不是内部或外部命令")
        Catch ex As Exception
            Logger.Warn(ex, "检测 winget 失败")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 运行 winget 并把它的百分比进度翻译成 0~1 回报（解析不到百分比时按时间缓慢推进）。
    ''' 返回进程退出码。
    ''' </summary>
    Private Function RunWinget(Arguments As String, Report As Action(Of Double)) As Integer
        Dim Psi As New ProcessStartInfo With {
            .FileName = "winget",
            .Arguments = Arguments,
            .UseShellExecute = False,
            .CreateNoWindow = True,
            .RedirectStandardOutput = True,
            .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8,
            .StandardErrorEncoding = Encoding.UTF8
        }
        Dim Buffer As New Text.StringBuilder
        Using Proc = StartProcess(Psi)
            Dim Reader As New Thread(
                Sub()
                    Try
                        Dim Chunk(511) As Char
                        Dim Count As Integer = Proc.StandardOutput.Read(Chunk, 0, Chunk.Length)
                        While Count > 0
                            SyncLock Buffer
                                Buffer.Append(Chunk, 0, Count)
                                If Buffer.Length > 2000 Then Buffer.Remove(0, Buffer.Length - 2000)
                            End SyncLock
                            Count = Proc.StandardOutput.Read(Chunk, 0, Chunk.Length)
                        End While
                    Catch
                    End Try
                End Sub) With {.IsBackground = True}
            Reader.Start()
            Dim Started As Date = Now
            Dim Deadline As Date = Started.AddMinutes(10)
            Dim LastPercent As Integer = -1
            While Not Proc.HasExited
                If Now > Deadline Then
                    Try : Proc.Kill() : Catch : End Try
                    Exit While
                End If
                Thread.Sleep(300)
                Dim Snapshot As String
                SyncLock Buffer
                    Snapshot = Buffer.ToString()
                End SyncLock
                Dim Match = System.Text.RegularExpressions.Regex.Match(Snapshot, "(\d{1,3})\s*%")
                If Match.Success Then
                    Dim Percent As Integer
                    If Integer.TryParse(Match.Groups(1).Value, Percent) AndAlso Percent <> LastPercent Then
                        LastPercent = Percent
                        Report(Math.Min(0.99, Math.Max(0.02, Percent / 100.0)))
                    End If
                Else
                    'winget 没打印百分比时，按时间给一个不超过 0.6 的保守进度，避免进度条卡死
                    Dim Seconds As Double = (Now - Started).TotalSeconds
                    Report(Math.Min(0.6, 0.05 + Seconds / 300.0))
                End If
            End While
            Try
                Proc.WaitForExit(5000)
            Catch
            End Try
            Return Proc.ExitCode
        End Using
    End Function

    ''' <summary>运行一个命令并读取标准输出（不弹窗口）。</summary>
    Private Function RunProcessRead(FileName As String, Arguments As String, TimeoutMs As Integer) As String
        Dim Psi As New ProcessStartInfo With {
            .FileName = FileName,
            .Arguments = Arguments,
            .UseShellExecute = False,
            .CreateNoWindow = True,
            .RedirectStandardOutput = True,
            .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8
        }
        Using P = StartProcess(Psi)
            Dim Task = P.StandardOutput.ReadToEndAsync()
            If Not P.WaitForExit(TimeoutMs) Then
                Try : P.Kill() : Catch : End Try
                Return ""
            End If
            Return Task.Result
        End Using
    End Function

#End Region

#Region "GDK 版安装与启动"

    ''' <summary>GDK 正式版的包名（GDK 版与 UWP 版的包名不同）。</summary>
    Public Const GdkRetailName As String = "Microsoft.MinecraftWindows"

    ''' <summary>GDK 预览版的包名。</summary>
    Public Const GdkPreviewName As String = "Microsoft.MinecraftWindowsBeta"

    ''' <summary>本机已注册的一个 GDK 版基岩版包。</summary>
    Public Class BedrockGdkPackage
        Public Name As String = ""
        Public PackageFullName As String = ""
        Public FamilyName As String = ""
        Public Version As String = ""
        Public InstallLocation As String = ""
        Public Aumid As String = ""
        ''' <summary>retail 或 preview。</summary>
        Public Channel As String = "retail"

        Public ReadOnly Property Display As String
            Get
                Return Name & " " & Version
            End Get
        End Property

        ''' <summary>是否以"解包目录"方式注册（不是从安装包部署的）。</summary>
        Public ReadOnly Property IsLoose As Boolean
            Get
                Return InstallLocation <> "" AndAlso
                       Not InstallLocation.StartsWithF("C:\Program Files\WindowsApps", True) AndAlso
                       Not InstallLocation.StartsWithF("C:\XboxGames", True)
            End Get
        End Property
    End Class

    ''' <summary>
    ''' 列出本机已注册的 GDK 版基岩版包。必须在工作线程调用。
    ''' GDK 版的包名与 UWP 版（Microsoft.MinecraftUWP）完全不同，必须单独查询，
    ''' 否则会出现"明明装了 GDK 版却识别不到"的情况。
    ''' </summary>
    Public Function BedrockGdkPackages() As List(Of BedrockGdkPackage)
        Dim Result As New List(Of BedrockGdkPackage)
        Try
            Dim Script As String =
                "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false); $ErrorActionPreference='SilentlyContinue'; " &
                "Get-AppxPackage | Where-Object { $_.Name -eq '" & GdkRetailName & "' -or $_.Name -eq '" & GdkPreviewName & "' } | ForEach-Object { " &
                "$m = Get-AppxPackageManifest $_.PackageFullName; " &
                "$apps = @($m.Package.Applications.Application); " &
                "$id = if ($apps.Count -gt 0 -and $apps[0].Id) { $apps[0].Id } else { 'App' }; " &
                "[Console]::Write($_.Name + '|' + $_.PackageFullName + '|' + $_.PackageFamilyName + '|' + [string]$_.Version + '|' + $_.InstallLocation + '|' + $_.PackageFamilyName + '!' + $id + '@@') }"
            '控制台会把过长的行折成多行，这里用 @@ 作记录分隔符，先去掉换行再解析
            Dim Raw As String = RunPowerShellRead(Script, 30000)
            Raw = Raw.Replace(vbCrLf, "").Replace(vbCr, "").Replace(vbLf, "")
            For Each Record In Raw.Split({"@@"}, StringSplitOptions.RemoveEmptyEntries)
                Dim Parts As String() = Record.Trim().Split("|"c)
                If Parts.Length < 6 OrElse Parts(0) = "" Then Continue For
                Result.Add(New BedrockGdkPackage With {
                    .Name = Parts(0),
                    .PackageFullName = Parts(1),
                    .FamilyName = Parts(2),
                    .Version = Parts(3),
                    .InstallLocation = Parts(4),
                    .Aumid = Parts(5),
                    .Channel = If(Parts(0).EndsWithF(GdkPreviewName, True), "preview", "retail")})
            Next
        Catch ex As Exception
            Logger.Warn(ex, "查询 GDK 版基岩版失败")
        End Try
        Return Result
    End Function

    ''' <summary>按渠道找本机已注册的 GDK 包，没有则返回 Nothing。</summary>
    Public Function BedrockGdkFindPackage(Channel As String) As BedrockGdkPackage
        Dim List = BedrockGdkPackages()
        Dim Matched = List.FirstOrDefault(Function(p) p.Channel = Channel)
        If Matched Is Nothing AndAlso List.Any Then Matched = List(0)
        Return Matched
    End Function

    ''' <summary>该目录是不是解包后的 GDK 游戏本体（含清单与主程序）。</summary>
    Public Function BedrockGdkLooksUnpacked(Folder As String) As Boolean
        If String.IsNullOrEmpty(Folder) Then Return False
        Dim Path As String = PathUtils.AddSlashSuffix(Folder)
        Return FileUtils.Exists(Path & "AppxManifest.xml") AndAlso FileUtils.Exists(Path & "Minecraft.Windows.exe")
    End Function

    ''' <summary>系统是否允许注册松散应用包（等价于是否开启开发者模式）。</summary>
    Public Function BedrockDevModeEnabled() As Boolean
        Try
            Using Key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey("SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock")
                If Key Is Nothing Then Return False
                Return CInt(If(Key.GetValue("AllowDevelopmentWithoutDevLicense", 0), 0)) = 1
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "读取开发者模式状态失败")
            Return False
        End Try
    End Function

    ''' <summary>
    ''' 把解包后的 GDK 游戏目录注册成系统里的应用包，等价于 wdapp 安装完成后的注册步骤。
    ''' 注册成功后该目录就是游戏的安装位置，可以直接从启动器启动。必须在工作线程调用。
    ''' </summary>
    Public Function BedrockGdkRegisterFolder(Folder As String) As BedrockGdkPackage
        If Not BedrockGdkLooksUnpacked(Folder) Then
            Throw New Exception("这个文件夹里没有 AppxManifest.xml 与 Minecraft.Windows.exe，不是解包后的基岩版目录")
        End If
        If Not BedrockDevModeEnabled() Then
            Throw New Exception("系统没有开启「开发者模式」。请到 设置 → 系统 → 开发者选项 打开「开发人员模式」后再试")
        End If
        Dim Manifest As String = PathUtils.AddSlashSuffix(Folder) & "AppxManifest.xml"
        Logger.Info($"[Bedrock] 注册 GDK 包：{Manifest}")
        Dim Script As String =
            "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false); " &
            "$ErrorActionPreference='Stop'; " &
            "try { Add-AppxPackage -Register '" & Manifest & "' -ErrorAction Stop; exit 0 } " &
            "catch { Write-Output $_.Exception.Message; exit 1 }"
        Dim Output As String = ""
        Dim Code As Integer = RunPowerShellScript(Script, 600000, Output)
        If Code <> 0 Then Throw New Exception("注册失败：" & If(Output.Trim() = "", "未知错误", Output.Trim()))
        Dim All As List(Of BedrockGdkPackage) = BedrockGdkPackages()
        Dim Matched As BedrockGdkPackage = All.FirstOrDefault(
            Function(p) p.InstallLocation.TrimEnd("\"c).Equals(Folder.TrimEnd("\"c), StringComparison.OrdinalIgnoreCase))
        '路径含中文时控制台编码可能对不上，只有一个包时直接认定是它
        If Matched Is Nothing AndAlso All.Count = 1 Then Matched = All(0)
        If Matched Is Nothing Then Throw New Exception("注册命令已执行，但系统里查不到 GDK 版基岩版，请查看日志")
        Logger.Info($"[Bedrock] GDK 包注册成功：{Matched.Display}（{Matched.InstallLocation}）")
        Return Matched
    End Function

    ''' <summary>
    ''' 安装 GDK 版安装包（.msixvc）。Windows 部署器可以直接安装 MSIXVC，
    ''' 但若同名应用已经用"解包目录"方式注册过，会报 0x80073CFB（不允许打包版覆盖未打包版），
    ''' 这时先移除那个解包注册（只注销，不删除源文件）再装。必须在工作线程调用。
    ''' </summary>
    Public Sub BedrockInstallGdkPackage(Path As String)
        If Not FileUtils.Exists(Path) Then Throw New FileNotFoundException("安装包不存在", Path)
        Logger.Info($"[Bedrock] 安装 GDK 安装包：{Path}")
        Try
            BedrockInstallAppx(Path)
            Return
        Catch ex As Exception
            If Not IsPackageNameConflict(ex.Message) Then Throw
            Logger.Info("[Bedrock] 同名应用已有解包注册，先移除再安装：" & ex.Message)
        End Try
        Dim Loose As New List(Of BedrockGdkPackage)
        Try
            Loose = BedrockGdkPackages().Where(Function(p) p.IsLoose).ToList()
        Catch ex As Exception
            Logger.Warn(ex, "查询解包注册失败")
        End Try
        If Not Loose.Any Then
            Throw New Exception("系统里已经装了同名应用且无法自动移除，请先在 设置 → 应用 → 已安装的应用 里卸载它再重试")
        End If
        For Each Pkg In Loose
            Logger.Info($"[Bedrock] 移除解包注册：{Pkg.PackageFullName}（文件保留在 {Pkg.InstallLocation}）")
            Dim Output As String = ""
            Dim Code As Integer = RunPowerShellScript(
                "$ErrorActionPreference='Stop'; Remove-AppxPackage -Package '" & Pkg.PackageFullName & "'; exit 0", 180000, Output)
            If Code <> 0 Then Logger.Warn("[Bedrock] 移除解包注册失败：" & Output)
        Next
        BedrockInstallAppx(Path)
    End Sub

    ''' <summary>安装失败的报错是不是"同名应用已存在（未打包版本）"这一类冲突。</summary>
    Private Function IsPackageNameConflict(Message As String) As Boolean
        If String.IsNullOrEmpty(Message) Then Return False
        Dim Upper As String = Message.ToUpperInvariant()
        Return Upper.Contains("80073CFB") OrElse Message.Contains("未打包") OrElse Upper.Contains("UNPACKAGED")
    End Function

    ''' <summary>在版本目录里找已下载的 GDK 安装包，找不到返回空字符串。</summary>
    Public Function BedrockFindLocalPackage(Folder As String) As String
        If Not DirectoryUtils.Exists(Folder) Then Return ""
        Dim Files = IO.Directory.GetFiles(Folder, "*.msixvc")
        If Files.Length = 0 Then Files = IO.Directory.GetFiles(Folder, "*.appx")
        If Files.Length = 0 Then Return ""
        Return Files.OrderByDescending(Function(f) New IO.FileInfo(f).Length).First()
    End Function

    ''' <summary>检查 Microsoft GameInput 是否已安装（GDK 版基岩版必需）。</summary>
    Public Function BedrockGamingInputVersion() As String
        Try
            Return RunPowerShellRead("(Get-AppxPackage -Name 'Microsoft.GameInput').Version", 15000)
        Catch ex As Exception
            Logger.Warn(ex, "查询 GameInput 失败")
            Return ""
        End Try
    End Function

    ''' <summary>确保 GDK 版运行依赖（Gaming Services + GameInput）就绪，不阻塞启动。</summary>
    Public Sub BedrockEnsureGdkRuntime()
        Dim DepReady As Boolean = BedrockEnsureGamingServices()
        If BedrockGamingInputVersion() = "" Then
            Logger.Info("[Bedrock] 未找到 Microsoft GameInput，打开商店页面")
            Try
                StartProcess("explorer.exe", "ms-windows-store://search/?query=Microsoft%20GameInput")
            Catch ex As Exception
                Logger.Warn(ex, "打开 GameInput 商店页面失败")
            End Try
            DepReady = False
        End If
        If Not DepReady Then Logger.Warn("[Bedrock] GDK 运行依赖可能不完整")
    End Sub

    ''' <summary>启动一个已注册的 GDK 版基岩版。explorer 激活失败时自动改用 PowerShell 启动。</summary>
    Public Sub BedrockGdkLaunchPkg(Pkg As BedrockGdkPackage)
        If Pkg Is Nothing Then Throw New ArgumentNullException(NameOf(Pkg))
        Dim Target As String = If(String.IsNullOrEmpty(Pkg.Aumid) OrElse Pkg.Aumid.EndsWith("!"), Pkg.FamilyName & "!App", Pkg.Aumid)
        Logger.Info($"[Bedrock] 启动 GDK 版：{Pkg.Display}（{Target}，安装位置 {Pkg.InstallLocation}）")
        Try
            StartProcess("explorer.exe", "shell:AppsFolder\" & Target)
            Return
        Catch ex As Exception
            Logger.Warn(ex, "explorer 激活 GDK 包失败，尝试 PowerShell 激活")
        End Try
        Dim Output As String = ""
        Dim Code As Integer = RunPowerShellScript(
            "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false); " &
            "Start-Process -FilePath 'shell:AppsFolder\" & Target.Replace("'", "''") & "'; exit 0", 30000, Output)
        If Code <> 0 Then Throw New Exception("启动 GDK 版失败：" & Output)
    End Sub

    ''' <summary>
    ''' 在本机常见位置寻找解包后的 GDK 游戏目录（含 AppxManifest.xml 与 Minecraft.Windows.exe）。
    ''' 找到的目录可以直接注册安装。只读扫描，不会修改任何文件。必须在工作线程调用。
    ''' </summary>
    Public Function BedrockGdkScanUnpacked() As List(Of String)
        Dim Roots As New List(Of String)
        For Each Special In {Environment.SpecialFolder.Desktop, Environment.SpecialFolder.UserProfile,
                             Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.ProgramFiles}
            Try
                Dim Path As String = Environment.GetFolderPath(Special)
                If Path <> "" Then Roots.Add(Path)
            Catch
            End Try
        Next
        Roots.Add("C:\XboxGames")
        Try
            Roots.Add(McFolderSelected)
        Catch
        End Try
        '已注册包所在目录的旁边，往往还放着别的解包版本
        Try
            For Each Pkg In BedrockGdkPackages()
                If Pkg.InstallLocation <> "" Then Roots.Add(IO.Path.GetDirectoryName(Pkg.InstallLocation.TrimEnd("\"c)))
            Next
        Catch
        End Try
        Dim Result As New List(Of String)
        Dim Visited As Integer = 0
        For Each Root In Roots.Where(Function(r) Not String.IsNullOrEmpty(r)).Distinct()
            If DirectoryUtils.Exists(Root) Then ScanUnpackedFolder(Root, 0, Result, Visited)
        Next
        Return Result.Distinct().ToList()
    End Function

    Private Sub ScanUnpackedFolder(Folder As String, Depth As Integer, Result As List(Of String), ByRef Visited As Integer)
        If Depth > 4 OrElse Visited > 3000 OrElse Result.Count >= 10 Then Return
        Visited += 1
        Try
            If BedrockGdkLooksUnpacked(Folder) Then
                Result.Add(Folder)
                Return
            End If
            For Each SubDir In IO.Directory.GetDirectories(Folder)
                Dim Name As String = IO.Path.GetFileName(SubDir)
                If Name.StartsWith(".") OrElse Name = "node_modules" OrElse Name = "WindowsApps" OrElse
                   Name = "Packages" OrElse Name = "System Volume Information" OrElse Name = "$Recycle.Bin" Then Continue For
                ScanUnpackedFolder(SubDir, Depth + 1, Result, Visited)
            Next
        Catch
            '无权限访问的目录直接跳过
        End Try
    End Sub

    ''' <summary>运行一段 PowerShell 脚本并返回退出码，输出写入 Output。</summary>
    Private Function RunPowerShellScript(Script As String, TimeoutMs As Integer, ByRef Output As String) As Integer
        Dim Psi As New ProcessStartInfo With {
            .FileName = "powershell.exe",
            .Arguments = "-NoProfile -NonInteractive -Command """ & Script & """",
            .UseShellExecute = False,
            .CreateNoWindow = True,
            .RedirectStandardOutput = True,
            .RedirectStandardError = True,
            .StandardOutputEncoding = Encoding.UTF8,
            .StandardErrorEncoding = Encoding.UTF8
        }
        Using P = StartProcess(Psi)
            Dim OutTask = P.StandardOutput.ReadToEndAsync()
            Dim ErrTask = P.StandardError.ReadToEndAsync()
            If Not P.WaitForExit(TimeoutMs) Then
                Try : P.Kill() : Catch : End Try
                Output = "命令执行超时"
                Return -1
            End If
            Output = (OutTask.Result & vbCrLf & ErrTask.Result).Trim()
            Return P.ExitCode
        End Using
    End Function

#End Region

#Region "账号登录组件"

    ''' <summary>
    ''' 基岩版的微软账户登录由游戏自身通过 Xbox 身份系统完成，启动器无法代替它登录。
    ''' 这里只检查登录所依赖的系统组件是否齐全，返回缺失组件的中文名称（空列表表示齐全）。
    ''' 通过 AppModel 仓库的注册表项判断，避免每次启动都拉起 PowerShell。
    ''' </summary>
    Public Function BedrockMissingSignInComponents() As List(Of String)
        Dim Missing As New List(Of String)
        If Not IsAppxFamilyRegistered("Microsoft.XboxIdentityProvider_8wekyb3d8bbwe") Then
            Missing.Add("Xbox Identity Provider（Xbox 身份提供程序）")
        End If
        If Not IsAppxFamilyRegistered("Microsoft.GamingServices_8wekyb3d8bbwe") Then
            Missing.Add("Gaming Services（Xbox 游戏服务）")
        End If
        Return Missing
    End Function

    ''' <summary>该应用包家族是否为当前用户注册过（等价于 Get-AppxPackage 能查到，但不启动进程）。</summary>
    Private Function IsAppxFamilyRegistered(Family As String) As Boolean
        Try
            Using Key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    "Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Families\" & Family)
                Return Key IsNot Nothing
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "查询应用包家族失败：" & Family)
            Return True '查询失败时不误报缺失
        End Try
    End Function

    ''' <summary>
    ''' 安装基岩版登录所需组件：Gaming Services 走 winget，Xbox Identity Provider 缺失时打开商店搜索页。
    ''' 必须在工作线程调用。返回是否全部就绪。
    ''' </summary>
    Public Function BedrockInstallSignInComponents() As Boolean
        Dim Ready As Boolean = True
        If BedrockSignInComponentVersion("Microsoft.GamingServices") = "" Then
            Ready = BedrockEnsureGamingServices() AndAlso Ready
        End If
        If BedrockSignInComponentVersion("Microsoft.XboxIdentityProvider") = "" Then
            Hint("正在打开微软商店的 Xbox Identity Provider 页面……", HintType.Blue)
            StartProcess("explorer.exe", "ms-windows-store://search/?query=Xbox%20Identity%20Provider")
            Ready = False
        End If
        Return Ready
    End Function

    Private Function BedrockSignInComponentVersion(Name As String) As String
        Try
            Return RunPowerShellRead($"(Get-AppxPackage -Name '{Name}').Version")
        Catch ex As Exception
            Logger.Warn(ex, "查询组件失败：" & Name)
            Return "unknown" '查询失败时不误判为缺失
        End Try
    End Function

#End Region

#Region "地图（世界）"

    ''' <summary>
    ''' 已安装的基岩版地图（世界）信息。每个世界对应 minecraftWorlds 下的一个文件夹。
    ''' </summary>
    Public Class BedrockWorldInfo
        ''' <summary>世界文件夹的完整路径。</summary>
        Public Path As String = ""
        ''' <summary>世界文件夹名（游戏自己用的随机串，或导入时生成的名字）。</summary>
        Public FolderName As String = ""
        ''' <summary>显示名，取自 levelname.txt，缺失时用文件夹名。</summary>
        Public Name As String = ""
        ''' <summary>世界文件夹占用的字节数。</summary>
        Public Size As Long = 0
        ''' <summary>最后游玩时间（level.dat 的修改时间）。</summary>
        Public Modified As Date = New Date(0)
        ''' <summary>世界图标（world_icon.jpeg）路径，没有则为空字符串。</summary>
        Public Icon As String = ""
    End Class

    ''' <summary>
    ''' 基岩版地图（世界）的存放目录，位于游戏的 com.mojang\minecraftWorlds\ 下。
    ''' </summary>
    Public Function BedrockWorldFolder(Preview As Boolean, BuildType As String) As String
        Return BedrockMojangFolder(Preview, BuildType) & "minecraftWorlds\"
    End Function

    ''' <summary>
    ''' 读取世界文件夹里的 levelname.txt。兼容 UTF-8（含 BOM）与 UTF-16，读取失败返回空字符串。
    ''' </summary>
    Private Function ReadWorldName(Folder As String) As String
        Dim NamePath As String = PathUtils.AddSlashSuffix(Folder) & "levelname.txt"
        If Not FileUtils.Exists(NamePath) Then Return ""
        Try
            Dim Bytes As Byte() = IO.File.ReadAllBytes(NamePath)
            If Bytes.Length = 0 Then Return ""
            If Bytes.Length >= 2 AndAlso Bytes(0) = &HFF AndAlso Bytes(1) = &HFE Then Return Encoding.Unicode.GetString(Bytes, 2, Bytes.Length - 2).Trim()
            If Bytes.Length >= 2 AndAlso Bytes(0) = &HFE AndAlso Bytes(1) = &HFF Then Return Encoding.BigEndianUnicode.GetString(Bytes, 2, Bytes.Length - 2).Trim()
            Dim Start As Integer = 0
            If Bytes.Length >= 3 AndAlso Bytes(0) = &HEF AndAlso Bytes(1) = &HBB AndAlso Bytes(2) = &HBF Then Start = 3
            Return Encoding.UTF8.GetString(Bytes, Start, Bytes.Length - Start).Trim()
        Catch ex As Exception
            Logger.Warn(ex, "读取世界名称失败：" & NamePath)
            Return ""
        End Try
    End Function

    ''' <summary>
    ''' 列出已安装的地图（世界），按最后游玩时间降序排列。
    ''' </summary>
    Public Function BedrockWorldList(Preview As Boolean, BuildType As String) As List(Of BedrockWorldInfo)
        Dim Result As New List(Of BedrockWorldInfo)
        Dim Folder As String = BedrockWorldFolder(Preview, BuildType)
        If Not DirectoryUtils.Exists(Folder) Then Return Result
        For Each SubDir In Directory.GetDirectories(Folder)
            Try
                Dim LevelDat As String = PathUtils.AddSlashSuffix(SubDir) & "level.dat"
                '没有 level.dat 的目录不是世界（例如残留的空文件夹、世界模板缓存）
                If Not FileUtils.Exists(LevelDat) Then Continue For
                Dim Info As New BedrockWorldInfo With {.Path = SubDir, .FolderName = Path.GetFileName(SubDir)}
                Info.Name = ReadWorldName(SubDir)
                If Info.Name = "" Then Info.Name = Info.FolderName
                Info.Size = BedrockFolderSize(SubDir)
                Info.Modified = IO.File.GetLastWriteTime(LevelDat)
                Dim Icon As String = PathUtils.AddSlashSuffix(SubDir) & "world_icon.jpeg"
                If FileUtils.Exists(Icon) Then Info.Icon = Icon
                Result.Add(Info)
            Catch ex As Exception
                Logger.Warn(ex, "读取基岩版地图失败：" & SubDir)
            End Try
        Next
        Return Result.OrderByDescending(Function(w) w.Modified).ToList()
    End Function

    ''' <summary>
    ''' 递归找出世界根目录（含 level.dat 的目录，最多向下两层），即一个完整的地图。
    ''' </summary>
    Private Sub FindWorldRoots(Folder As String, Roots As List(Of String), Optional Depth As Integer = 0)
        If FileUtils.Exists(PathUtils.AddSlashSuffix(Folder) & "level.dat") Then
            Roots.Add(Folder)
            Return
        End If
        If Depth >= 2 Then Return
        For Each SubDir In Directory.GetDirectories(Folder)
            FindWorldRoots(SubDir, Roots, Depth + 1)
        Next
    End Sub

    ''' <summary>
    ''' 导入地图：支持 .mcworld（本质是 zip）、.zip，以及 .mctemplate 等同样是 zip 的格式。
    ''' 压缩包里可以有一个或多个世界文件夹。必须在工作线程调用。返回 (成功数, 失败数)。
    ''' </summary>
    Public Function BedrockWorldImport(Files As IEnumerable(Of String), Preview As Boolean, BuildType As String) As (Imported As Integer, Failed As Integer)
        Dim Imported As Integer = 0, Failed As Integer = 0
        Dim Temp As String = PathTemp & "BedrockWorldTemp\"
        Dim TargetRoot As String = BedrockWorldFolder(Preview, BuildType)
        For Each PkgPath In Files
            Try
                If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Directory.CreateDirectory(Temp)
                '不按扩展名分发：.mcworld / .mctemplate / .zip 都是标准 zip
                IO.Compression.ZipFile.ExtractToDirectory(PkgPath, Temp)
                Dim Roots As New List(Of String)
                FindWorldRoots(Temp.TrimEnd("\"c), Roots)
                If Not Roots.Any Then Throw New Exception("压缩包里没有找到地图数据（缺少 level.dat），不是有效的基岩版地图")
                Directory.CreateDirectory(TargetRoot)
                For Each Root In Roots
                    '优先沿用世界原来的文件夹名，重名时加序号；游戏按文件夹区分世界，名字本身不影响读取
                    Dim Name As String = Path.GetFileName(Root.TrimEnd("\"c))
                    If String.IsNullOrWhiteSpace(Name) OrElse Name.StartsWithF("BedrockWorldTemp") Then
                        Name = "Imported_" & Date.Now.ToString("yyyyMMdd_HHmmss")
                    End If
                    Dim Target As String = PathUtils.AddSlashSuffix(TargetRoot) & Name
                    Dim Index As Integer = 2
                    While DirectoryUtils.Exists(Target)
                        Target = PathUtils.AddSlashSuffix(TargetRoot) & Name & "_" & Index
                        Index += 1
                    End While
                    BedrockCopyFolder(Root, Target)
                    Imported += 1
                    Logger.Info($"[Bedrock] 已导入地图：{ReadWorldName(Root)} → {Target}（来源 {PkgPath}）")
                Next
            Catch ex As Exception
                Failed += 1
                Logger.Error(ex, "导入基岩版地图失败：" & PkgPath)
            Finally
                Try
                    If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Catch
                End Try
            End Try
        Next
        Return (Imported, Failed)
    End Function

    ''' <summary>
    ''' 删除一个已安装的地图（世界）。
    ''' </summary>
    Public Sub BedrockWorldDelete(Info As BedrockWorldInfo)
        If Info Is Nothing OrElse Not DirectoryUtils.Exists(Info.Path) Then Return
        Directory.Delete(Info.Path, True)
    End Sub

#End Region

End Module
