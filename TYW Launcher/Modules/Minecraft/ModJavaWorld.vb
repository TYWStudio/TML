Imports System.IO.Compression
Imports System.Text

''' <summary>
''' Java 版地图（世界）管理：读取、导入、删除，以及从 level.dat 中提取地图图标。
''' </summary>
Public Module ModJavaWorld

    ''' <summary>一个已安装的 Java 版世界，对应 saves 下的一个文件夹。</summary>
    Public Class JavaWorldInfo
        ''' <summary>世界文件夹的完整路径。</summary>
        Public Path As String = ""
        ''' <summary>世界文件夹名。</summary>
        Public FolderName As String = ""
        ''' <summary>地图名称，取自 level.dat 的 LevelName，读取失败时用文件夹名。</summary>
        Public Name As String = ""
        ''' <summary>世界文件夹占用的字节数。</summary>
        Public Size As Long = 0
        ''' <summary>最后游玩时间（优先取 level.dat 的 LastPlayed，否则取文件修改时间）。</summary>
        Public Modified As Date = New Date(0)
        ''' <summary>地图图标的本地图片路径，没有图标时为空字符串。</summary>
        Public Icon As String = ""
    End Class

    ''' <summary>从 level.dat 中提取的图标缓存目录。</summary>
    Private ReadOnly Property IconCacheFolder As String
        Get
            Return PathTemp & "JavaWorldIcons\"
        End Get
    End Property

    ''' <summary>
    ''' 当前版本的地图存放目录。Java 版地图位于版本隔离目录的 saves 下。
    ''' </summary>
    Public Function JavaWorldFolder(Instance As McInstance) As String
        If Instance Is Nothing Then Return ""
        Dim Unused = Instance.PathIndie '触发版本隔离自动判定
        Return PathUtils.AddSlashSuffix(Instance.PathIndie) & "saves\"
    End Function

    ''' <summary>列出当前版本已安装的所有地图，按最后游玩时间降序排列。</summary>
    Public Function JavaWorldList(Instance As McInstance) As List(Of JavaWorldInfo)
        Dim Result As New List(Of JavaWorldInfo)
        Dim Folder = JavaWorldFolder(Instance)
        If Not DirectoryUtils.Exists(Folder) Then Return Result
        For Each SubDir In Directory.GetDirectories(Folder)
            Try
                Dim LevelDat As String = PathUtils.AddSlashSuffix(SubDir) & "level.dat"
                If Not FileUtils.Exists(LevelDat) Then Continue For '没有 level.dat 的目录不是世界
                Dim Info As New JavaWorldInfo With {
                    .Path = SubDir,
                    .FolderName = Path.GetFileName(SubDir),
                    .Size = JavaFolderSize(SubDir),
                    .Modified = IO.File.GetLastWriteTime(LevelDat)
                }
                Try
                    Dim Level = ReadLevelDat(LevelDat)
                    If Not String.IsNullOrWhiteSpace(Level.Name) Then Info.Name = Level.Name.Trim()
                    If Level.LastPlayed > 0 Then
                        Dim Last = Date.FromFileTimeUtc(Level.LastPlayed).ToLocalTime()
                        If Last > New Date(2000, 1, 1) AndAlso Last < Date.Now.AddDays(1) Then Info.Modified = Last
                    End If
                    If Level.Icon IsNot Nothing AndAlso Level.Icon.Length > 0 Then
                        Info.Icon = SaveIconCache(SubDir, Level.Icon)
                    End If
                Catch ex As Exception
                    Logger.Warn(ex, "解析 level.dat 失败：" & LevelDat)
                End Try
                If String.IsNullOrEmpty(Info.Name) Then Info.Name = Info.FolderName
                If String.IsNullOrEmpty(Info.Icon) Then
                    Dim Fallback As String = PathUtils.AddSlashSuffix(SubDir) & "icon.png"
                    If FileUtils.Exists(Fallback) Then Info.Icon = Fallback
                End If
                Result.Add(Info)
            Catch ex As Exception
                Logger.Warn(ex, "读取 Java 版地图失败：" & SubDir)
            End Try
        Next
        Return Result.OrderByDescending(Function(w) w.Modified).ToList()
    End Function

    ''' <summary>统计地图文件夹总大小。</summary>
    Private Function JavaFolderSize(Folder As String) As Long
        Dim Total As Long = 0
        For Each FilePath In DirectoryUtils.EnumerateFiles(Folder, True)
            Try
                Total += New FileInfo(FilePath).Length
            Catch
            End Try
        Next
        Return Total
    End Function

    ''' <summary>把 level.dat 的 Icon 字节数组写成 .png 缓存文件，避免直接占用地图文件。</summary>
    Private Function SaveIconCache(WorldPath As String, IconBytes As Byte()) As String
        Try
            Directory.CreateDirectory(IconCacheFolder)
            Dim Hash As String
            Using Sha = Security.Cryptography.SHA256.Create()
                Hash = BitConverter.ToString(Sha.ComputeHash(Encoding.UTF8.GetBytes(WorldPath))).Replace("-", "").Substring(0, 24).ToLowerInvariant()
            End Using
            Dim Target As String = IconCacheFolder & Hash & ".png"
            IO.File.WriteAllBytes(Target, IconBytes)
            Return Target
        Catch ex As Exception
            Logger.Warn(ex, "保存 Java 地图图标缓存失败：" & WorldPath)
            Return ""
        End Try
    End Function

    ''' <summary>递归找出世界根目录（含 level.dat 的目录，最多向下三层）。</summary>
    Private Sub FindWorldRoots(Folder As String, Roots As List(Of String), Optional Depth As Integer = 0)
        If FileUtils.Exists(PathUtils.AddSlashSuffix(Folder) & "level.dat") Then
            Roots.Add(Folder)
            Return
        End If
        If Depth >= 3 Then Return
        For Each SubDir In Directory.GetDirectories(Folder)
            FindWorldRoots(SubDir, Roots, Depth + 1)
        Next
    End Sub

    ''' <summary>把一个地图文件夹复制到当前版本的 saves 目录，自动避免重名。必须在工作线程调用。</summary>
    Private Function CopyWorldToSaves(Root As String, TargetRoot As String) As String
        Dim Name As String = Path.GetFileName(Root.TrimEnd("\"c))
        If String.IsNullOrWhiteSpace(Name) OrElse Name.StartsWithF("JavaWorldTemp") Then
            Name = "Imported_" & Date.Now.ToString("yyyyMMdd_HHmmss")
        End If
        '去除 Windows 不允许的字符
        For Each InvalidChar In Path.GetInvalidFileNameChars()
            Name = Name.Replace(InvalidChar, "_")
        Next
        Dim Target As String = PathUtils.AddSlashSuffix(TargetRoot) & Name
        Dim Index As Integer = 2
        While DirectoryUtils.Exists(Target)
            Target = PathUtils.AddSlashSuffix(TargetRoot) & Name & "_" & Index
            Index += 1
        End While
        DirectoryUtils.Copy(Root, Target)
        Return Target
    End Function

    ''' <summary>从 zip 压缩包导入地图。压缩包内可以有一个或多个世界文件夹。返回 (成功数, 失败数)。</summary>
    Public Function JavaWorldImportArchives(Files As IEnumerable(Of String), Instance As McInstance) As (Imported As Integer, Failed As Integer)
        Dim Imported As Integer = 0, Failed As Integer = 0
        Dim Temp As String = PathTemp & "JavaWorldTemp\"
        Dim TargetRoot As String = JavaWorldFolder(Instance)
        For Each PkgPath In Files
            Try
                If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Directory.CreateDirectory(Temp)
                FileUtils.ExtractToDirectory(PkgPath, Temp)
                Dim Roots As New List(Of String)
                FindWorldRoots(Temp.TrimEnd("\"c), Roots)
                If Not Roots.Any Then Throw New Exception("压缩包里没有找到地图数据（缺少 level.dat），不是有效的 Java 版地图")
                Directory.CreateDirectory(TargetRoot)
                For Each Root In Roots
                    Dim Target = CopyWorldToSaves(Root, TargetRoot)
                    Imported += 1
                    Logger.Info($"[JavaWorld] 已导入地图：{Path.GetFileName(Root)} → {Target}（来源 {PkgPath}）")
                Next
            Catch ex As Exception
                Failed += 1
                Logger.Error(ex, "导入 Java 版地图压缩包失败：" & PkgPath)
            Finally
                Try
                    If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Catch
                End Try
            End Try
        Next
        Return (Imported, Failed)
    End Function

    ''' <summary>从文件夹导入地图（所选文件夹本身或其子文件夹中含有 level.dat）。返回 (成功数, 失败数)。</summary>
    Public Function JavaWorldImportFolders(Folders As IEnumerable(Of String), Instance As McInstance) As (Imported As Integer, Failed As Integer)
        Dim Imported As Integer = 0, Failed As Integer = 0
        Dim TargetRoot As String = JavaWorldFolder(Instance)
        For Each Folder In Folders
            Try
                Dim Roots As New List(Of String)
                FindWorldRoots(Folder.TrimEnd("\"c), Roots)
                If Not Roots.Any Then Throw New Exception("文件夹里没有找到地图数据（缺少 level.dat），不是有效的 Java 版地图文件夹")
                Directory.CreateDirectory(TargetRoot)
                For Each Root In Roots
                    If PathUtils.IsParentOf(TargetRoot, Root) Then Continue For '不允许把 saves 内的地图复制给自己
                    Dim Target = CopyWorldToSaves(Root, TargetRoot)
                    Imported += 1
                    Logger.Info($"[JavaWorld] 已导入地图文件夹：{Root} → {Target}")
                Next
            Catch ex As Exception
                Failed += 1
                Logger.Error(ex, "导入 Java 版地图文件夹失败：" & Folder)
            End Try
        Next
        Return (Imported, Failed)
    End Function

    ''' <summary>删除一个已安装的 Java 版地图。</summary>
    Public Sub JavaWorldDelete(Info As JavaWorldInfo, Instance As McInstance)
        If Info Is Nothing OrElse Not DirectoryUtils.Exists(Info.Path) Then Return
        Dim TargetRoot As String = JavaWorldFolder(Instance)
        If Not PathUtils.IsParentOf(TargetRoot, Info.Path) Then Throw New Exception("地图路径不在当前版本的 saves 目录中，已拒绝删除")
        Directory.Delete(Info.Path, True)
        If Not String.IsNullOrEmpty(Info.Icon) AndAlso PathUtils.IsParentOf(IconCacheFolder, Info.Icon) Then
            Try
                FileUtils.Delete(Info.Icon)
            Catch
            End Try
        End If
    End Sub

#Region "level.dat（GZip + NBT）精简解析"

    Private Class NbtReader
        Private ReadOnly Data As Byte()
        Private Pos As Integer = 0

        Public Sub New(Bytes As Byte())
            Data = Bytes
        End Sub

        Private Function ReadByte() As Byte
            If Pos >= Data.Length Then Throw New EndOfStreamException("NBT 数据不完整")
            Dim B = Data(Pos)
            Pos += 1
            Return B
        End Function

        Private Function ReadUInt16() As UShort
            Return CUShort((CInt(ReadByte()) << 8) Or ReadByte())
        End Function

        Private Function ReadInt32() As Integer
            Dim B0 = CInt(ReadByte()), B1 = CInt(ReadByte()), B2 = CInt(ReadByte()), B3 = CInt(ReadByte())
            Return (B0 << 24) Or (B1 << 16) Or (B2 << 8) Or B3
        End Function

        Private Function ReadInt64() As Long
            Dim High = CLng(ReadInt32())
            Dim Low = CLng(ReadInt32()) And &HFFFFFFFFL
            Return (High << 32) Or Low
        End Function

        Private Sub SkipBytes(Len As Long)
            If Len < 0 OrElse Pos + Len > Data.Length Then Throw New EndOfStreamException("NBT 数据不完整")
            Pos += CInt(Len)
        End Sub

        Private Function ReadString() As String
            Dim Len = CInt(ReadUInt16())
            If Pos + Len > Data.Length Then Throw New EndOfStreamException("NBT 字符串不完整")
            Dim Result = Encoding.UTF8.GetString(Data, Pos, Len)
            Pos += Len
            Return Result
        End Function

        Private Sub SkipPayload(TagType As Byte, Optional Depth As Integer = 0)
            If Depth > 32 Then Throw New Exception("NBT 嵌套层级过深")
            Select Case TagType
                Case 1, 2, 3, 4, 5, 6
                    SkipBytes(If(TagType = 1 OrElse TagType = 2, If(TagType = 1, 1, 2), If(TagType = 3 OrElse TagType = 5, 4, 8)))
                Case 7, 11, 12
                    Dim Count = ReadInt32()
                    Dim Unit As Integer = If(TagType = 7, 1, If(TagType = 11, 4, 8))
                    SkipBytes(CLng(Count) * Unit)
                Case 8
                    ReadString()
                Case 9
                    Dim ElemType = ReadByte()
                    Dim Count = ReadInt32()
                    If Count < 0 OrElse Count > 1000000 Then Throw New Exception("NBT 列表长度异常")
                    For I = 1 To Count
                        SkipPayload(ElemType, Depth + 1)
                    Next
                Case 10
                    While True
                        Dim SubType = ReadByte()
                        If SubType = 0 Then Exit While
                        ReadString()
                        SkipPayload(SubType, Depth + 1)
                    End While
                Case Else
                    Throw New Exception("未知的 NBT 标签类型：" & TagType)
            End Select
        End Sub

        ''' <summary>解析复合标签，提取 LevelName、Icon、LastPlayed，并递归进入 Data 子复合标签。</summary>
        Public Function ReadCompound(Optional Depth As Integer = 0) As (Name As String, Icon As Byte(), LastPlayed As Long)
            If Depth > 32 Then Throw New Exception("NBT 嵌套层级过深")
            Dim Name As String = "", Icon As Byte() = Nothing, LastPlayed As Long = 0
            While True
                Dim TagType = ReadByte()
                If TagType = 0 Then Exit While
                Dim Key = ReadString()
                If TagType = 10 AndAlso Key = "Data" Then
                    Dim SubResult = ReadCompound(Depth + 1)
                    If Not String.IsNullOrEmpty(SubResult.Name) Then Name = SubResult.Name
                    If SubResult.Icon IsNot Nothing Then Icon = SubResult.Icon
                    If SubResult.LastPlayed > 0 Then LastPlayed = SubResult.LastPlayed
                ElseIf TagType = 8 AndAlso Key = "LevelName" Then
                    Name = ReadString()
                ElseIf TagType = 7 AndAlso Key = "Icon" Then
                    Dim Len = ReadInt32()
                    If Len > 0 AndAlso Len <= 16 * 1024 * 1024 Then
                        If Pos + Len > Data.Length Then Throw New EndOfStreamException("NBT 图标数据不完整")
                        Icon = New Byte(Len - 1) {}
                        Array.Copy(Data, Pos, Icon, 0, Len)
                    End If
                    SkipBytes(Len)
                ElseIf TagType = 4 AndAlso Key = "LastPlayed" Then
                    LastPlayed = ReadInt64()
                Else
                    SkipPayload(TagType, Depth + 1)
                End If
            End While
            Return (Name, Icon, LastPlayed)
        End Function
    End Class

    ''' <summary>读取 level.dat（gzip 压缩的 NBT），返回地图名、图标 PNG 字节和最后游玩时间。</summary>
    Private Function ReadLevelDat(LevelDatPath As String) As (Name As String, Icon As Byte(), LastPlayed As Long)
        Dim Bytes = IO.File.ReadAllBytes(LevelDatPath)
        Dim Raw As Byte()
        If Bytes.Length >= 2 AndAlso Bytes(0) = &H1F AndAlso Bytes(1) = &H8B Then
            Using MS As New MemoryStream(Bytes), GZ As New GZipStream(MS, CompressionMode.Decompress), Out As New MemoryStream()
                GZ.CopyTo(Out)
                Raw = Out.ToArray()
            End Using
        Else
            Raw = Bytes
        End If
        Dim Reader As New NbtReader(Raw)
        Dim RootType = Reader.ReadByte()
        If RootType <> 10 Then Throw New Exception("level.dat 不是有效的 NBT 复合标签")
        Dim RootName = Reader.ReadString() '根标签名，通常为空
        Return Reader.ReadCompound()
    End Function

#End Region

End Module
