Imports System.IO
Imports System.IO.Compression
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json

''' <summary>整合包种类。</summary>
Public Enum ModpackKind
    Unknown = 0
    CurseForge = 1
    Modrinth = 2
    HMCL = 3
    MMC = 4
    MCBBS = 5
    LauncherZip = 6
    PlainZip = 7
End Enum

''' <summary>
''' 整合包导入（对应 Windows 版 ModModpack）。支持 Modrinth(.mrpack)、CurseForge(zip)、
''' 带启动器的压缩包，以及普通 .minecraft 压缩包；HMCL / MMC / MCBBS 的包按通用规则解压。
''' 所有安装都落进「当前游戏目录」，也就是版本选择页里选中的那个文件夹。
''' </summary>
Public Module ModModpack

    Public Function KindName(kind As ModpackKind) As String
        Select Case kind
            Case ModpackKind.CurseForge : Return "CurseForge"
            Case ModpackKind.Modrinth : Return "Modrinth"
            Case ModpackKind.HMCL : Return "HMCL"
            Case ModpackKind.MMC : Return "MultiMC"
            Case ModpackKind.MCBBS : Return "MCBBS"
            Case ModpackKind.LauncherZip, ModpackKind.PlainZip : Return "游戏压缩包"
            Case Else : Return "未知"
        End Select
    End Function

    ''' <summary>仅识别种类，不改动任何文件。</summary>
    Public Function Detect(filePath As String) As ModpackKind
        If Not File.Exists(filePath) Then Throw New FileNotFoundException("找不到整合包文件：" & filePath)
        Dim ext = Path.GetExtension(filePath).ToLowerInvariant
        If ext = ".rar" Then Throw New Exception("无法直接读取 rar 整合包，请先解压后重新压缩成 zip 再导入。")
        If ext <> ".zip" AndAlso ext <> ".mrpack" Then Throw New Exception("不支持的整合包格式：" & ext)

        Using archive = ZipFile.OpenRead(filePath)
            Dim base = FindBase(archive, "mcbbs.packmeta")
            If base IsNot Nothing Then Return ModpackKind.MCBBS
            base = FindBase(archive, "mmc-pack.json")
            If base IsNot Nothing Then Return ModpackKind.MMC
            base = FindBase(archive, "modrinth.index.json")
            If base IsNot Nothing Then Return ModpackKind.Modrinth
            base = FindBase(archive, "manifest.json")
            If base IsNot Nothing Then Return ModpackKind.CurseForge
            base = FindBase(archive, "modpack.json")
            If base IsNot Nothing Then Return ModpackKind.HMCL
            If FindBase(archive, "modpack.zip") IsNot Nothing OrElse FindBase(archive, "modpack.mrpack") IsNot Nothing Then Return ModpackKind.LauncherZip
            For Each entry In archive.Entries
                If entry.FullName.Contains("/versions/") AndAlso entry.FullName.EndsWith(".json") Then Return ModpackKind.PlainZip
            Next
            Return ModpackKind.Unknown
        End Using
    End Function

    ''' <summary>
    ''' 安装整合包到当前游戏目录。report(0~1, 描述)，cancel 返回 True 时中止。
    ''' 返回新装好的实例名（找不到版本 JSON 时返回空串）。
    ''' </summary>
    Public Function Install(filePath As String, Optional instanceName As String = Nothing,
                            Optional report As Action(Of Double, String) = Nothing,
                            Optional cancel As Func(Of Boolean) = Nothing) As String
        If cancel Is Nothing Then cancel = Function() False
        If report Is Nothing Then report = AddressOf NoReport
        Dim kind = Detect(filePath)
        Dim gameDir = ModPaths.McFolder
        Directory.CreateDirectory(gameDir)
        Dim name = SafeName(If(instanceName, Path.GetFileNameWithoutExtension(filePath)))
        If name = "" Then name = "整合包"

        report(0.02, "正在读取 " & KindName(kind) & " 整合包")
        Using archive = ZipFile.OpenRead(filePath)
            If kind = ModpackKind.Modrinth Then Return InstallModrinth(archive, gameDir, name, report, cancel)
            If kind = ModpackKind.CurseForge Then Return InstallCurseForge(archive, gameDir, name, report, cancel)

            ' HMCL / MMC / MCBBS / 带启动器的压缩包 / 普通压缩包：
            ' 统一把整包解压到游戏目录，Refresh 后版本列表自然出现。
            Dim base = FindBase(archive, "modpack.json")
            If base Is Nothing Then base = FindBase(archive, "mmc-pack.json")
            If base Is Nothing Then base = FindBase(archive, "mcbbs.packmeta")
            If base Is Nothing Then base = FindMinecraftRoot(archive)
            If base Is Nothing Then base = ""
            Extract(archive, base, "", gameDir, report, cancel)
            report(0.98, "正在刷新版本列表")
            ModVersion.Invalidate()
            report(1, "整合包已导入：" & gameDir)
            Return FindPlainVersion(gameDir, base)
        End Using
    End Function

#Region "Modrinth"

    Private Function InstallModrinth(archive As ZipArchive, gameDir As String, name As String,
                                     report As Action(Of Double, String), cancel As Func(Of Boolean)) As String
        Dim base = FindBase(archive, "modrinth.index.json")
        Dim json = ReadEntry(archive, base & "modrinth.index.json")
        Using doc = JsonDocument.Parse(json)
            Dim root = doc.RootElement
            Dim deps As JsonElement = Nothing
            If root.TryGetProperty("dependencies", deps) Then
                Dim gameVer = JsonStr(deps, "minecraft")
                Dim loaderId = FirstLoader(deps)
                report(0.08, "正在安装 Minecraft " & gameVer)
                InstallLoader(gameVer, loaderId, name, Sub(p, s) report(0.08 + 0.27 * p, s), cancel)
            End If

            Dim files As JsonElement = Nothing
            Dim total As Integer = If(root.TryGetProperty("files", files), files.GetArrayLength(), 0)
            Dim done As Integer = 0
            report(0.36, "正在下载 Mod 与资源文件（共 " & total & " 个）")
            If total > 0 Then
                For Each f In files.EnumerateArray()
                    CheckCancel(cancel)
                    Dim rel = JsonStr(f, "path")
                    If rel = "" Then Continue For
                    Dim dest = SafePath(gameDir, rel)
                    Dim url = JsonStr(f, "url")
                    Dim hash = ""
                    Dim hashes As JsonElement = Nothing
                    If f.TryGetProperty("hashes", hashes) Then
                        hash = JsonStr(hashes, "sha1")
                        If hash = "" Then hash = JsonStr(hashes, "sha512")
                    End If
                    If Not FileReady(dest, hash) AndAlso url <> "" Then
                        Directory.CreateDirectory(Path.GetDirectoryName(dest))
                        Dim tmp = dest & ".download"
                        If Not ModNet.DownloadFile(url, tmp) Then
                            ' 官方 CDN 不通时再试 MCIM 镜像
                            If Not ModNet.DownloadFile(ModResource.MirrorMod(url), tmp) Then
                                Throw New Exception("下载失败：" & rel)
                            End If
                        End If
                        If hash <> "" AndAlso Not HashMatches(tmp, hash) Then
                            File.Delete(tmp)
                            Throw New Exception("文件校验失败：" & rel)
                        End If
                        File.Move(tmp, dest, True)
                    End If
                    done += 1
                    If done Mod 3 = 0 OrElse done = total Then
                        report(0.36 + 0.55 * done / total, "下载资源文件（" & done & "/" & total & "）")
                    End If
                Next
            End If
        End Using

        report(0.93, "正在解压 overrides")
        Extract(archive, base, "overrides/", gameDir, Sub(p, s) report(0.93 + 0.05 * p, s), cancel)
        ModVersion.Invalidate()
        report(1, "Modrinth 整合包已导入")
        Return ""
    End Function

#End Region

#Region "CurseForge"

    Private Function InstallCurseForge(archive As ZipArchive, gameDir As String, name As String,
                                       report As Action(Of Double, String), cancel As Func(Of Boolean)) As String
        Dim base = FindBase(archive, "manifest.json")
        Dim json = ReadEntry(archive, base & "manifest.json")
        Using doc = JsonDocument.Parse(json)
            Dim root = doc.RootElement
            Dim mc As JsonElement = Nothing
            Dim gameVer = ""
            If root.TryGetProperty("minecraft", mc) Then gameVer = JsonStr(mc, "version")
            If gameVer = "" Then Throw New Exception("CurseForge 整合包未提供 Minecraft 版本")

            Dim loaderId = ""
            Dim loaders As JsonElement = Nothing
            If mc.TryGetProperty("modLoaders", loaders) AndAlso loaders.GetArrayLength() > 0 Then
                loaderId = JsonStr(loaders(0), "id")
            End If
            report(0.08, "正在安装 Minecraft " & gameVer)
            InstallLoader(gameVer, loaderId, name, Sub(p, s) report(0.08 + 0.27 * p, s), cancel)

            Dim files As JsonElement = Nothing
            Dim total As Integer = If(root.TryGetProperty("files", files), files.GetArrayLength(), 0)
            Dim done As Integer = 0
            report(0.36, "正在下载 Mod（共 " & total & " 个）")
            If total > 0 Then
                For Each f In files.EnumerateArray()
                    CheckCancel(cancel)
                    Dim required As Boolean = True
                    Dim reqEl As JsonElement = Nothing
                    If f.TryGetProperty("required", reqEl) Then required = reqEl.GetBoolean()
                    If Not required Then Continue For
                    Dim projectId = JsonStr(f, "projectID")
                    Dim fileId = JsonStr(f, "fileID")
                    If projectId = "" OrElse fileId = "" Then Continue For
                    Dim rel = JsonStr(f, "filePath")
                    If rel = "" Then rel = "mods"
                    Dim dest = SafePath(gameDir, rel)
                    If File.Exists(dest) Then
                        done += 1
                        Continue For
                    End If
                    Dim url = CfDownloadUrl(projectId, fileId)
                    Directory.CreateDirectory(Path.GetDirectoryName(dest))
                    Dim tmp = dest & ".download"
                    Dim ok = False
                    For Each u In CfUrls(url)
                        If ModNet.DownloadFile(u, tmp) Then ok = True : Exit For
                    Next
                    If Not ok Then Throw New Exception("下载 CurseForge 文件失败：" & rel & "（" & projectId & "/" & fileId & "）")
                    File.Move(tmp, dest, True)
                    done += 1
                    If done Mod 3 = 0 OrElse done = total Then
                        report(0.36 + 0.55 * done / total, "下载 Mod（" & done & "/" & total & "）")
                    End If
                Next
            End If
        End Using

        report(0.93, "正在解压 overrides")
        Extract(archive, base, "overrides/", gameDir, Sub(p, s) report(0.93 + 0.05 * p, s), cancel)
        ModVersion.Invalidate()
        report(1, "CurseForge 整合包已导入")
        Return ""
    End Function

#Region "加载器"

    ''' <summary>从 dependencies 里取第一个客户端加载器 id（forge / fabric-loader / neoforge）。</summary>
    Private Function FirstLoader(deps As JsonElement) As String
        For Each key In {"forge", "neoforge", "fabric-loader", "quilt-loader"}
            Dim v = JsonStr(deps, key)
            If v <> "" Then Return key & "-" & v
        Next
        Return ""
    End Function

    Private Sub InstallLoader(gameVer As String, loaderId As String, instanceName As String,
                              report As Action(Of Double, String), cancel As Func(Of Boolean))
        If String.IsNullOrWhiteSpace(loaderId) Then
            EnsureVanilla(gameVer, report, cancel)
            Return
        End If
        Dim id = loaderId.Trim
        If id.StartsWith("forge-", StringComparison.OrdinalIgnoreCase) Then
            ModLoader.InstallForge(LoaderKind.Forge, gameVer, id.Substring(6), instanceName, report, cancel)
        ElseIf id.StartsWith("neoforge-", StringComparison.OrdinalIgnoreCase) Then
            ModLoader.InstallForge(LoaderKind.NeoForge, gameVer, id.Substring(9), instanceName, report, cancel)
        ElseIf id.StartsWith("fabric-loader-", StringComparison.OrdinalIgnoreCase) Then
            ModLoader.InstallMetaLoader(LoaderKind.Fabric, gameVer, id.Substring(14), instanceName, report, cancel)
        ElseIf id.StartsWith("fabric-", StringComparison.OrdinalIgnoreCase) Then
            ModLoader.InstallMetaLoader(LoaderKind.Fabric, gameVer, id.Substring(7), instanceName, report, cancel)
        ElseIf id.StartsWith("quilt-loader-", StringComparison.OrdinalIgnoreCase) Then
            ModLoader.InstallMetaLoader(LoaderKind.Quilt, gameVer, id.Substring(13), instanceName, report, cancel)
        ElseIf id.StartsWith("quilt-", StringComparison.OrdinalIgnoreCase) Then
            ModLoader.InstallMetaLoader(LoaderKind.Quilt, gameVer, id.Substring(6), instanceName, report, cancel)
        Else
            EnsureVanilla(gameVer, report, cancel)
        End If
    End Sub

    ''' <summary>无加载器的整合包：确保原版版本已经装好。</summary>
    Private Sub EnsureVanilla(gameVer As String, report As Action(Of Double, String), cancel As Func(Of Boolean))
        If String.IsNullOrWhiteSpace(gameVer) Then Return
        CheckCancel(cancel)
        If ModVersion.ListVersions(True).Any(Function(v) v.Id = gameVer) Then Return
        Dim url = ""
        For Each v In ModDownload.Manifest(True)
            If v.Id = gameVer Then url = v.Url : Exit For
        Next
        If url = "" Then Throw New Exception("找不到 Minecraft " & gameVer & " 的版本信息")
        ModDownload.Install(gameVer, url, report, cancel)
    End Sub

#End Region

    Private Function CfDownloadUrl(projectId As String, fileId As String) As String
        Try
            Dim doc = ModResource.ResRequest("https://api.curseforge.com/v1/mods/" & projectId & "/files/" & fileId)
            Dim data = doc.GetProperty("data")
            Dim url = JsonStr(data, "downloadUrl")
            If url <> "" Then Return url
            Dim fileName = JsonStr(data, "fileName")
            If fileName <> "" AndAlso fileId.Length > 4 Then
                Return "https://edge.forgecdn.net/files/" & fileId.Substring(0, 4) & "/" & fileId.Substring(4) & "/" & fileName
            End If
        Catch ex As Exception
            ModLog.Err(ex, "查询 CurseForge 文件地址 " & projectId & "/" & fileId)
        End Try
        Return ""
    End Function

    Private Function CfUrls(url As String) As List(Of String)
        Dim result As New List(Of String)
        If url = "" Then Return result
        result.Add(url)
        Dim mirrored = ModResource.MirrorMod(url)
        If Not result.Contains(mirrored) Then result.Add(mirrored)
        If url.Contains("edge.forgecdn.net") Then
            Dim alt = url.Replace("edge.forgecdn.net", "media.forgecdn.net")
            If Not result.Contains(alt) Then result.Add(alt)
        End If
        Return result
    End Function

#End Region

#Region "通用辅助"

    Private Sub Extract(archive As ZipArchive, base As String, prefix As String, gameDir As String,
                        report As Action(Of Double, String), cancel As Func(Of Boolean))
        Dim fullPrefix = base & prefix
        Dim entries = archive.Entries.Where(Function(e) Not String.IsNullOrEmpty(e.Name) AndAlso
                                                       e.FullName.StartsWith(fullPrefix, StringComparison.OrdinalIgnoreCase)).ToList
        For i = 0 To entries.Count - 1
            CheckCancel(cancel)
            Dim e = entries(i)
            Dim rel = e.FullName.Substring(fullPrefix.Length).Replace("/"c, Path.DirectorySeparatorChar)
            Dim dest = SafePath(gameDir, rel)
            Directory.CreateDirectory(Path.GetDirectoryName(dest))
            Try
                e.ExtractToFile(dest, True)
            Catch ex As Exception
                ModLog.Err(ex, "解压整合包文件 " & e.FullName)
            End Try
            If entries.Count > 20 AndAlso i Mod 20 = 0 Then
                report(i / entries.Count, "解压 " & i & "/" & entries.Count)
            End If
        Next
        report(1, "解压完成")
    End Sub

    Private Function FindBase(archive As ZipArchive, marker As String) As String
        For Each e In archive.Entries
            Dim name = e.FullName.Replace("\"c, "/"c)
            If name.Equals(marker, StringComparison.OrdinalIgnoreCase) Then Return ""
            '只看根目录或一级子目录，避免把 overrides/config 里的同名文件当成整合包清单
            If name.EndsWith("/" & marker, StringComparison.OrdinalIgnoreCase) Then
                Dim prefix = name.Substring(0, name.Length - marker.Length).TrimEnd("/"c)
                If Not prefix.Contains("/") Then Return prefix & "/"
            End If
        Next
        Return Nothing
    End Function

    ''' <summary>找压缩包里 .minecraft 或 versions/&lt;id&gt;/&lt;id&gt;.json 所在的游戏根目录。</summary>
    Private Function FindMinecraftRoot(archive As ZipArchive) As String
        For Each e In archive.Entries
            Dim parts = e.FullName.Replace("\"c, "/"c).Split("/"c)
            For i = 0 To parts.Length - 1
                If parts(i).Equals(".minecraft", StringComparison.OrdinalIgnoreCase) Then
                    Dim head = If(i = 0, "", String.Join("/", parts.Take(i)) & "/")
                    Return head & ".minecraft/"
                End If
                If i + 2 < parts.Length AndAlso parts(i).Equals("versions", StringComparison.OrdinalIgnoreCase) AndAlso
                   parts(i + 2).EndsWith(".json", StringComparison.OrdinalIgnoreCase) AndAlso
                   String.Equals(Path.GetFileNameWithoutExtension(parts(i + 2)), parts(i + 1), StringComparison.OrdinalIgnoreCase) Then
                    Return If(i = 0, "", String.Join("/", parts.Take(i)) & "/")
                End If
            Next
        Next
        Return Nothing
    End Function

    Private Function FindPlainVersion(gameDir As String, base As String) As String
        Try
            Dim dir = Path.Combine(gameDir, "versions")
            If Not Directory.Exists(dir) Then Return ""
            Dim found = Directory.GetDirectories(dir).OrderByDescending(Function(d) Directory.GetLastWriteTime(d)).FirstOrDefault
            If found Is Nothing Then Return ""
            Return Path.GetFileName(found)
        Catch
            Return ""
        End Try
    End Function

    Private Function ReadEntry(archive As ZipArchive, path As String) As String
        Dim e = archive.GetEntry(path)
        If e Is Nothing Then
            e = archive.Entries.FirstOrDefault(Function(x) x.FullName.Equals(path, StringComparison.OrdinalIgnoreCase))
        End If
        If e Is Nothing Then Throw New Exception("整合包缺少文件：" & path)
        Using s = New StreamReader(e.Open(), Encoding.UTF8)
            Return s.ReadToEnd()
        End Using
    End Function

    Private Sub NoReport(p As Double, s As String)
    End Sub

    Private Function JsonStr(el As JsonElement, key As String) As String
        Dim v As JsonElement = Nothing
        If el.ValueKind = JsonValueKind.Object AndAlso el.TryGetProperty(key, v) Then
            If v.ValueKind = JsonValueKind.Number Then Return v.GetRawText()
            If v.ValueKind = JsonValueKind.String Then Return If(v.GetString(), "")
        End If
        Return ""
    End Function

    Private Function SafeName(name As String) As String
        If name Is Nothing Then Return ""
        Dim invalid = Path.GetInvalidFileNameChars()
        Dim sb As New StringBuilder
        For Each ch In name
            If invalid.Contains(ch) OrElse ch = "/"c OrElse ch = "\"c Then sb.Append("_"c) Else sb.Append(ch)
        Next
        Dim result = sb.ToString.Trim(" "c, "."c)
        If result.Length > 60 Then result = result.Substring(0, 60)
        Return result
    End Function

    ''' <summary>阻止 ../ 之类的路径跳出游戏目录。</summary>
    Private Function SafePath(root As String, relative As String) As String
        Dim rel = relative.Replace("\"c, "/"c).TrimStart("/"c)
        Dim full = Path.GetFullPath(Path.Combine(root, rel.Replace("/"c, Path.DirectorySeparatorChar)))
        Dim withSep = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar
        If Not full.StartsWith(withSep, StringComparison.OrdinalIgnoreCase) Then
            Throw New Exception("整合包里有越界路径，已拒绝解压：" & relative)
        End If
        Return full
    End Function

    Private Function FileReady(path As String, hash As String) As Boolean
        If Not File.Exists(path) Then Return False
        If New FileInfo(path).Length = 0 Then Return False
        If hash <> "" Then Return HashMatches(path, hash)
        Return True
    End Function

    Private Function HashMatches(path As String, expected As String) As Boolean
        Try
            Using algorithm = If(expected.Length = 40, DirectCast(SHA1.Create(), HashAlgorithm), DirectCast(SHA512.Create(), HashAlgorithm))
                Using fs = File.OpenRead(path)
                    Dim actual = BitConverter.ToString(algorithm.ComputeHash(fs)).Replace("-", "").ToLowerInvariant()
                    Return actual = expected.ToLowerInvariant()
                End Using
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Sub CheckCancel(cancel As Func(Of Boolean))
        If cancel IsNot Nothing AndAlso cancel() Then Throw New OperationCanceledException
    End Sub

#End Region

End Module
