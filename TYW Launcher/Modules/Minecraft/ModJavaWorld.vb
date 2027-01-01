Imports System.IO.Compression
Imports System.Text
Imports System.Windows
Imports System.Windows.Documents
Imports System.Windows.Media
Imports System.Windows.Threading

''' <summary>
''' Java 版地图（世界）管理：读取、导入、导出、删除，以及从 level.dat 中提取地图图标与格式化名称。
''' </summary>
Public Module ModJavaWorld

    ''' <summary>一个已安装的 Java 版世界，对应 saves 下的一个文件夹。</summary>
    Public Class JavaWorldInfo
        ''' <summary>世界文件夹的完整路径。</summary>
        Public Path As String = ""
        ''' <summary>世界文件夹名。</summary>
        Public FolderName As String = ""
        ''' <summary>地图名称，取自 level.dat 的 LevelName（保留 § 格式化代码），读取失败时用文件夹名。</summary>
        Public Name As String = ""
        ''' <summary>去除 § 格式化代码后的纯文本名称，用于提示、弹窗与导出文件名。</summary>
        Public DisplayName As String = ""
        ''' <summary>世界文件夹占用的字节数。</summary>
        Public Size As Long = 0
        ''' <summary>最后游玩时间（优先取 level.dat 的 LastPlayed，否则取文件修改时间）。</summary>
        Public Modified As Date = New Date(0)
        ''' <summary>地图图标的本地图片路径，没有图标时为空字符串。</summary>
        Public Icon As String = ""
        ''' <summary>地图所属的游戏版本（取自 level.dat 的 Data.Version.Name，读取失败时为空）。</summary>
        Public GameVersion As String = ""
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
                    Info.GameVersion = Level.GameVersion
                Catch ex As Exception
                    Logger.Warn(ex, "解析 level.dat 失败：" & LevelDat)
                End Try
                If String.IsNullOrEmpty(Info.Name) Then Info.Name = Info.FolderName
                Info.DisplayName = CleanMinecraftText(Info.Name)
                If String.IsNullOrEmpty(Info.DisplayName) Then Info.DisplayName = Info.FolderName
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

    ''' <summary>
    ''' 判断地图是否匹配搜索关键词：范围涵盖原始名称（含 § 代码）、纯文本名称、文件夹名、完整路径、
    ''' 游戏版本、大小与最后游玩时间；空格分词后任一关键词命中任一字段即匹配，不区分大小写。
    ''' </summary>
    Public Function JavaWorldMatches(Info As JavaWorldInfo, Keyword As String) As Boolean
        If String.IsNullOrWhiteSpace(Keyword) Then Return True
        If Info Is Nothing Then Return False
        Dim Fields As New List(Of String) From {
            Info.Name, Info.DisplayName, Info.FolderName, Info.Path, Info.GameVersion,
            FormatWorldSize(Info.Size),
            If(Info.Modified > New Date(2000, 1, 1), Info.Modified.ToString("yyyy-MM-dd HH:mm") & " " & Info.Modified.ToString("yyyy/MM/dd"), "")
        }
        Dim SearchText As String = String.Join(" ", Fields).ToLowerInvariant()
        For Each Word In Keyword.Split({" "c, "　"c}, StringSplitOptions.RemoveEmptyEntries)
            If SearchText.Contains(Word.ToLowerInvariant()) Then Return True
        Next
        Return False
    End Function

    Private Function FormatWorldSize(Size As Long) As String
        If Size >= 1024L * 1024L Then Return (Size / 1024.0 / 1024.0).ToString("0.0") & " MB"
        If Size >= 1024 Then Return (Size / 1024.0).ToString("0") & " KB"
        Return Size & " B"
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

    ''' <summary>把一个地图文件夹复制到当前版本的 saves 目录，自动避免重名；NewLevelName 非空时同时写入 level.dat 的 LevelName。必须在工作线程调用。</summary>
    Private Function CopyWorldToSaves(Root As String, TargetRoot As String, Optional NewLevelName As String = Nothing) As String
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
        If Not String.IsNullOrWhiteSpace(NewLevelName) Then JavaWorldRenameLevelName(Target, NewLevelName)
        Return Target
    End Function

    ''' <summary>上报导入进度（0~1），并在每一步检查是否已被取消。</summary>
    Private Sub ReportImportProgress(OnProgress As Action(Of Double), ShouldCancel As Func(Of Boolean), Value As Double)
        If ShouldCancel IsNot Nothing AndAlso ShouldCancel() Then Throw New OperationCanceledException("导入已取消")
        If OnProgress IsNot Nothing Then OnProgress(Math.Max(0, Math.Min(1, Value)))
    End Sub

    ''' <summary>从 zip 压缩包导入地图到指定版本。压缩包内可以有一个或多个世界文件夹。返回 (成功数, 失败数)。</summary>
    Public Function JavaWorldImportArchives(Files As IEnumerable(Of String), Instance As McInstance, Optional NewLevelName As String = Nothing,
                                            Optional OnProgress As Action(Of Double) = Nothing, Optional ShouldCancel As Func(Of Boolean) = Nothing) As (Imported As Integer, Failed As Integer)
        Return JavaWorldImportArchivesToFolder(Files, JavaWorldFolder(Instance), NewLevelName, OnProgress, ShouldCancel)
    End Function

    ''' <summary>从 zip 压缩包导入地图到指定 saves 文件夹。压缩包内可以有一个或多个世界文件夹。返回 (成功数, 失败数)。</summary>
    Public Function JavaWorldImportArchivesToFolder(Files As IEnumerable(Of String), TargetRoot As String, Optional NewLevelName As String = Nothing,
                                                    Optional OnProgress As Action(Of Double) = Nothing, Optional ShouldCancel As Func(Of Boolean) = Nothing) As (Imported As Integer, Failed As Integer)
        Dim Imported As Integer = 0, Failed As Integer = 0
        Dim FileList = Files.ToList()
        Dim Total As Double = Math.Max(1, FileList.Count)
        Dim Temp As String = PathTemp & "JavaWorldTemp\"
        For PkgIndex = 0 To FileList.Count - 1
            Dim PkgPath As String = FileList(PkgIndex)
            Dim Base As Double = PkgIndex / Total
            Dim Span As Double = 1.0 / Total
            Try
                ReportImportProgress(OnProgress, ShouldCancel, Base)
                If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Directory.CreateDirectory(Temp)
                FileUtils.ExtractToDirectory(PkgPath, Temp)
                ReportImportProgress(OnProgress, ShouldCancel, Base + Span * 0.45)
                Dim Roots As New List(Of String)
                FindWorldRoots(Temp.TrimEnd("\"c), Roots)
                If Not Roots.Any Then Throw New Exception("压缩包里没有找到地图数据（缺少 level.dat），不是有效的 Java 版地图")
                Directory.CreateDirectory(TargetRoot)
                For RootIndex = 0 To Roots.Count - 1
                    Dim Root As String = Roots(RootIndex)
                    Dim Target = CopyWorldToSaves(Root, TargetRoot, If(Imported = 0, NewLevelName, Nothing))
                    Imported += 1
                    Logger.Info($"[JavaWorld] 已导入地图：{Path.GetFileName(Root)} → {Target}（来源 {PkgPath}）")
                    ReportImportProgress(OnProgress, ShouldCancel, Base + Span * (0.45 + 0.55 * (RootIndex + 1) / Roots.Count))
                Next
            Catch ex As Exception
                If TypeOf ex Is OperationCanceledException Then Throw
                Failed += 1
                Logger.Error(ex, "导入 Java 版地图压缩包失败：" & PkgPath)
            Finally
                Try
                    If Directory.Exists(Temp) Then Directory.Delete(Temp, True)
                Catch
                End Try
            End Try
        Next
        ReportImportProgress(OnProgress, ShouldCancel, 1.0)
        Return (Imported, Failed)
    End Function

    ''' <summary>从文件夹导入地图（所选文件夹本身或其子文件夹中含有 level.dat）。返回 (成功数, 失败数)。</summary>
    Public Function JavaWorldImportFolders(Folders As IEnumerable(Of String), Instance As McInstance, Optional NewLevelName As String = Nothing,
                                           Optional OnProgress As Action(Of Double) = Nothing, Optional ShouldCancel As Func(Of Boolean) = Nothing) As (Imported As Integer, Failed As Integer)
        Dim Imported As Integer = 0, Failed As Integer = 0
        Dim FolderList = Folders.ToList()
        Dim Total As Double = Math.Max(1, FolderList.Count)
        Dim TargetRoot As String = JavaWorldFolder(Instance)
        For FolderIndex = 0 To FolderList.Count - 1
            Dim Folder As String = FolderList(FolderIndex)
            Dim Base As Double = FolderIndex / Total
            Dim Span As Double = 1.0 / Total
            Try
                ReportImportProgress(OnProgress, ShouldCancel, Base)
                Dim Roots As New List(Of String)
                FindWorldRoots(Folder.TrimEnd("\"c), Roots)
                If Not Roots.Any Then Throw New Exception("文件夹里没有找到地图数据（缺少 level.dat），不是有效的 Java 版地图文件夹")
                Directory.CreateDirectory(TargetRoot)
                Dim ValidRoots = Roots.Where(Function(r) Not PathUtils.IsParentOf(TargetRoot, r)).ToList() '不允许把 saves 内的地图复制给自己
                For RootIndex = 0 To ValidRoots.Count - 1
                    Dim Root As String = ValidRoots(RootIndex)
                    Dim Target = CopyWorldToSaves(Root, TargetRoot, If(Imported = 0, NewLevelName, Nothing))
                    Imported += 1
                    Logger.Info($"[JavaWorld] 已导入地图文件夹：{Root} → {Target}")
                    ReportImportProgress(OnProgress, ShouldCancel, Base + Span * (RootIndex + 1) / Math.Max(1, ValidRoots.Count))
                Next
            Catch ex As Exception
                If TypeOf ex Is OperationCanceledException Then Throw
                Failed += 1
                Logger.Error(ex, "导入 Java 版地图文件夹失败：" & Folder)
            End Try
        Next
        ReportImportProgress(OnProgress, ShouldCancel, 1.0)
        Return (Imported, Failed)
    End Function

    ''' <summary>探测待导入来源里的世界数量与默认地图名（取自 level.dat 的 LevelName）。用于导入前的命名弹窗。</summary>
    Public Function JavaWorldProbeImport(Source As String, IsArchive As Boolean) As (WorldCount As Integer, DefaultName As String)
        Dim Fallback As String = If(IsArchive, Path.GetFileNameWithoutExtension(Source), Path.GetFileName(Source.TrimEnd("\"c)))
        Try
            If IsArchive Then
                Dim Entries As New List(Of String)
                Using Archive = ZipFile.OpenRead(Source)
                    For Each E In Archive.Entries
                        Dim Parts = E.FullName.Replace("/"c, "\"c).Split({"\"c}, StringSplitOptions.RemoveEmptyEntries)
                        '只认最多三层目录下的 level.dat，与 FindWorldRoots 保持一致
                        If Parts.Length >= 1 AndAlso Parts.Length <= 4 AndAlso Parts(Parts.Length - 1).Equals("level.dat", StringComparison.OrdinalIgnoreCase) Then
                            Entries.Add(E.FullName)
                        End If
                    Next
                End Using
                If Not Entries.Any Then Return (0, Fallback)
                Dim FirstEntry As String = Entries.First()
                Dim Name As String = ""
                Using Archive = ZipFile.OpenRead(Source)
                    Dim E = Archive.GetEntry(FirstEntry)
                    If E IsNot Nothing Then
                        Using S = E.Open(), MS As New MemoryStream()
                            S.CopyTo(MS)
                            Name = ParseLevelDatName(MS.ToArray())
                        End Using
                    End If
                End Using
                Return (Entries.Count, If(String.IsNullOrWhiteSpace(Name), Fallback, Name.Trim()))
            Else
                Dim Roots As New List(Of String)
                FindWorldRoots(Source.TrimEnd("\"c), Roots)
                If Not Roots.Any Then Return (0, Fallback)
                Dim Name As String = ""
                Try
                    Name = ParseLevelDatName(IO.File.ReadAllBytes(PathUtils.AddSlashSuffix(Roots(0)) & "level.dat"))
                Catch
                End Try
                Return (Roots.Count, If(String.IsNullOrWhiteSpace(Name), Fallback, Name.Trim()))
            End If
        Catch ex As Exception
            Logger.Warn(ex, "探测待导入地图名称失败：" & Source)
            Return (0, Fallback)
        End Try
    End Function

    Private Function ParseLevelDatName(Bytes As Byte()) As String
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
        If Reader.ReadByte() <> 10 Then Return ""
        Reader.ReadString()
        Return Reader.ReadCompound().Name
    End Function

    ''' <summary>改写地图 level.dat 中的 LevelName（支持 § 颜色与格式代码），保留其它所有 NBT 标签不变。</summary>
    Public Sub JavaWorldRenameLevelName(WorldPath As String, NewName As String)
        If String.IsNullOrEmpty(NewName) Then Return
        JavaWorldRewriteLevelDat(WorldPath, NewName)
    End Sub

    ''' <summary>
    ''' 将地图 level.dat 的 LastPlayed 设为当前时间，使其在旧版 Minecraft 的单人游戏世界列表顶部。
    ''' 旧版（23w14a 之前）不支持 --quickPlaySingleplayer 启动参数，用此方式作为兼容方案。
    ''' </summary>
    Public Sub JavaWorldTouchLastPlayed(WorldPath As String)
        JavaWorldRewriteLevelDat(WorldPath, Nothing, True, Date.UtcNow.ToFileTimeUtc())
    End Sub

    ''' <summary>重写 level.dat 中的 LevelName / LastPlayed，完整保留其它 NBT 标签与数值。</summary>
    Private Sub JavaWorldRewriteLevelDat(WorldPath As String, Optional NewName As String = Nothing,
                                         Optional TouchLastPlayed As Boolean = False, Optional LastPlayed As Long = 0)
        Dim LevelDat As String = PathUtils.AddSlashSuffix(WorldPath) & "level.dat"
        If Not IO.File.Exists(LevelDat) Then Throw New FileNotFoundException("未找到 level.dat", LevelDat)
        Dim Bytes = IO.File.ReadAllBytes(LevelDat)
        Dim Raw As Byte()
        If Bytes.Length >= 2 AndAlso Bytes(0) = &H1F AndAlso Bytes(1) = &H8B Then
            Using MS As New MemoryStream(Bytes), GZ As New GZipStream(MS, CompressionMode.Decompress), Out As New MemoryStream()
                GZ.CopyTo(Out)
                Raw = Out.ToArray()
            End Using
        Else
            Raw = Bytes
        End If
        Dim Rewritten As Byte()
        Using Out As New MemoryStream(), Writer As New BinaryWriter(Out, Encoding.UTF8)
            Dim Rewriter As New NbtRewriter(Raw, Writer, NewName, TouchLastPlayed, LastPlayed)
            Rewriter.Rewrite()
            Writer.Flush()
            Rewritten = Out.ToArray()
        End Using
        Dim Compressed As Byte()
        Using Out As New MemoryStream()
            Using GZ As New GZipStream(Out, CompressionMode.Compress, True)
                GZ.Write(Rewritten, 0, Rewritten.Length)
            End Using
            Compressed = Out.ToArray()
        End Using
        Dim TempFile As String = LevelDat & ".rewrite.tmp"
        Try
            IO.File.WriteAllBytes(TempFile, Compressed)
            IO.File.Copy(TempFile, LevelDat, True)
        Finally
            Try
                If IO.File.Exists(TempFile) Then IO.File.Delete(TempFile)
            Catch
            End Try
        End Try
    End Sub

    ''' <summary>只重写 LevelName 字符串与（可选）LastPlayed 长整数的 NBT 重编码写入器，完整保留其它标签与数值。</summary>
    Private Class NbtRewriter
        Private ReadOnly Data As Byte()
        Private ReadOnly Writer As BinaryWriter
        Private ReadOnly NewName As String
        Private ReadOnly TouchLastPlayed As Boolean
        Private ReadOnly NewLastPlayed As Long
        Private Pos As Integer = 0
        Public Replaced As Boolean = False

        Public Sub New(Bytes As Byte(), Target As BinaryWriter, Name As String,
                       Optional TouchLast As Boolean = False, Optional LastPlayedValue As Long = 0)
            Data = Bytes
            Writer = Target
            NewName = Name
            TouchLastPlayed = TouchLast
            NewLastPlayed = LastPlayedValue
        End Sub

        Private Function ReadByte() As Byte
            If Pos >= Data.Length Then Throw New EndOfStreamException("NBT 数据不完整")
            Dim B = Data(Pos)
            Pos += 1
            Return B
        End Function

        Private Function ReadBytes(Length As Integer) As Byte()
            If Length < 0 OrElse Pos + Length > Data.Length Then Throw New EndOfStreamException("NBT 数据不完整")
            Dim Buf(Length - 1) As Byte
            Array.Copy(Data, Pos, Buf, 0, Length)
            Pos += Length
            Return Buf
        End Function

        Private Function ReadString() As String
            Dim Len = (CInt(ReadByte()) << 8) Or CInt(ReadByte())
            Return Encoding.UTF8.GetString(ReadBytes(Len))
        End Function

        Private Sub WriteString(Value As String)
            Dim Buf = Encoding.UTF8.GetBytes(Value)
            Writer.Write(CUShort(Buf.Length))
            Writer.Write(Buf)
        End Sub

        Public Sub Rewrite()
            Dim RootType = ReadByte()
            Writer.Write(RootType)
            If RootType <> 10 Then Throw New Exception("level.dat 不是有效的 NBT 复合标签")
            '根复合标签后紧跟一个 TAG_String 名称（通常为空串），必须先原样读写，
            '否则其两字节长度会被误判为 TAG_End，导致重写后的 level.dat 变成空 NBT。
            Dim RootName = ReadString()
            WriteString(RootName)
            WritePayload(RootType, RootName, 0)
        End Sub

        Private Sub WritePayload(TagType As Byte, Name As String, Depth As Integer)
            If Depth > 32 Then Throw New Exception("NBT 嵌套层级过深")
            Select Case TagType
                Case 8 'TAG_String
                    If Name = "LevelName" AndAlso Depth <= 1 Then
                        WriteString(NewName)
                        Replaced = True
                    Else
                        WriteString(ReadString())
                    End If
                Case 10 'TAG_Compound
                    While True
                        Dim SubType = ReadByte()
                        Writer.Write(SubType)
                        If SubType = 0 Then Exit While
                        Dim Key = ReadString()
                        WriteString(Key)
                        WritePayload(SubType, Key, Depth + 1)
                    End While
                Case 9 'TAG_List
                    Dim ElemType = ReadByte()
                    Dim Count = ReadInt32()
                    Writer.Write(ElemType)
                    Writer.Write(Count)
                    If Count < 0 OrElse Count > 1000000 Then Throw New Exception("NBT 列表长度异常")
                    For I = 1 To Count
                        WritePayload(ElemType, "", Depth + 1)
                    Next
                Case 1, 2, 3, 4, 5, 6
                    Dim Unit As Integer = If(TagType = 1, 1, If(TagType = 2, 2, If(TagType = 3 OrElse TagType = 4 OrElse TagType = 5, 4, 8)))
                    If TagType = 4 AndAlso TouchLastPlayed AndAlso Name = "LastPlayed" Then
                        Dim Buf = ReadBytes(8)
                        Dim V = NewLastPlayed
                        For I = 7 To 0 Step -1
                            Buf(I) = CByte(V And &HFF)
                            V >>= 8
                        Next
                        Writer.Write(Buf)
                        Replaced = True
                    Else
                        Writer.Write(ReadBytes(Unit))
                    End If
                Case 7, 11, 12 'TAG_ByteArray / TAG_IntArray / TAG_LongArray
                    Dim Len = ReadInt32()
                    Dim Unit As Integer = If(TagType = 7, 1, If(TagType = 11, 4, 8))
                    Writer.Write(Len)
                    Writer.Write(ReadBytes(CInt(CLng(Len) * Unit)))
                Case Else
                    Throw New Exception("未知的 NBT 标签类型：" & TagType)
            End Select
        End Sub

        Private Function ReadInt32() As Integer
            Dim B = ReadBytes(4)
            Return (CInt(B(0)) << 24) Or (CInt(B(1)) << 16) Or (CInt(B(2)) << 8) Or CInt(B(3))
        End Function
    End Class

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

    ''' <summary>把地图文件夹打包成 .zip，压缩包内以地图文件夹为根目录，可直接用本页的「导入地图」导回。
    ''' OnProgress 返回 0~1 的压缩进度，ShouldCancel 返回 True 时中止导出。</summary>
    Public Sub JavaWorldExport(Info As JavaWorldInfo, Instance As McInstance, ArchivePath As String,
                               Optional OnProgress As Action(Of Double) = Nothing,
                               Optional ShouldCancel As Func(Of Boolean) = Nothing)
        If Info Is Nothing OrElse Not DirectoryUtils.Exists(Info.Path) Then Throw New Exception("地图文件夹不存在")
        Dim TargetRoot As String = JavaWorldFolder(Instance)
        If Not PathUtils.IsParentOf(TargetRoot, Info.Path) Then Throw New Exception("地图路径不在当前版本的 saves 目录中，已拒绝导出")
        Dim TempPath As String = ArchivePath & ".tmp"
        Try
            If IO.File.Exists(TempPath) Then IO.File.Delete(TempPath)
            Dim AllFiles = DirectoryUtils.EnumerateFiles(Info.Path, True).ToList()
            Dim TotalBytes As Long = 0
            For Each FilePath In AllFiles
                Try
                    TotalBytes += New FileInfo(FilePath).Length
                Catch
                End Try
            Next
            If TotalBytes <= 0 Then TotalBytes = 1
            Dim BasePath As String = Info.Path.TrimEnd("\"c) & "\"
            Dim DoneBytes As Long = 0
            Using Archive As ZipArchive = ZipFile.Open(TempPath, ZipArchiveMode.Create)
                For Each FilePath In AllFiles
                    If ShouldCancel IsNot Nothing AndAlso ShouldCancel() Then Throw New OperationCanceledException("导出已取消")
                    Dim EntryName As String = FilePath
                    If EntryName.StartsWithF(BasePath) Then EntryName = EntryName.Substring(BasePath.Length)
                    EntryName = EntryName.Replace("\"c, "/"c)
                    If Not String.IsNullOrEmpty(EntryName) Then
                        Archive.CreateEntryFromFile(FilePath, EntryName, CompressionLevel.Optimal)
                    End If
                    Try
                        DoneBytes += New FileInfo(FilePath).Length
                    Catch
                    End Try
                    If OnProgress IsNot Nothing Then OnProgress(Math.Min(0.98, DoneBytes / CDbl(TotalBytes)))
                Next
            End Using
            If ShouldCancel IsNot Nothing AndAlso ShouldCancel() Then Throw New OperationCanceledException("导出已取消")
            If IO.File.Exists(ArchivePath) Then IO.File.Delete(ArchivePath)
            IO.File.Move(TempPath, ArchivePath)
            If OnProgress IsNot Nothing Then OnProgress(1.0)
        Finally
            Try
                If IO.File.Exists(TempPath) Then IO.File.Delete(TempPath)
            Catch
            End Try
        End Try
    End Sub

#Region "Minecraft § 格式化代码解析"

    ''' <summary>Minecraft 16 种标准颜色（§0 - §f）。</summary>
    Private ReadOnly MinecraftColors As Dictionary(Of Char, Color) = New Dictionary(Of Char, Color) From {
        {"0"c, Color.FromRgb(&H0, &H0, &H0)},
        {"1"c, Color.FromRgb(&H0, &H0, &HAA)},
        {"2"c, Color.FromRgb(&H0, &HAA, &H0)},
        {"3"c, Color.FromRgb(&H0, &HAA, &HAA)},
        {"4"c, Color.FromRgb(&HAA, &H0, &H0)},
        {"5"c, Color.FromRgb(&HAA, &H0, &HAA)},
        {"6"c, Color.FromRgb(&HFF, &HAA, &H0)},
        {"7"c, Color.FromRgb(&HAA, &HAA, &HAA)},
        {"8"c, Color.FromRgb(&H55, &H55, &H55)},
        {"9"c, Color.FromRgb(&H55, &H55, &HFF)},
        {"a"c, Color.FromRgb(&H55, &HFF, &H55)},
        {"b"c, Color.FromRgb(&H55, &HFF, &HFF)},
        {"c"c, Color.FromRgb(&HFF, &H55, &H55)},
        {"d"c, Color.FromRgb(&HFF, &H55, &HFF)},
        {"e"c, Color.FromRgb(&HFF, &HFF, &H55)},
        {"f"c, Color.FromRgb(&HFF, &HFF, &HFF)}
    }

    ''' <summary>判断某个字符是否为 Minecraft 格式代码（颜色或 k/l/m/n/o/r）。</summary>
    Private Function IsMinecraftFormatCode(C As Char) As Boolean
        Return MinecraftColors.ContainsKey(C) OrElse "klmnor".IndexOf(C) >= 0
    End Function

    ''' <summary>去掉 Minecraft § 格式化代码，返回纯文本名称。</summary>
    Public Function CleanMinecraftText(Text As String) As String
        If String.IsNullOrEmpty(Text) Then Return ""
        Dim Sb As New StringBuilder()
        Dim I As Integer = 0
        While I < Text.Length
            If Text(I) = "§"c AndAlso I + 1 < Text.Length Then
                Dim C = Char.ToLowerInvariant(Text(I + 1))
                If IsMinecraftFormatCode(C) Then
                    I += 2
                    Continue While
                End If
            End If
            Sb.Append(Text(I))
            I += 1
        End While
        Return Sb.ToString().Trim()
    End Function

    ''' <summary>把含 § 代码的文本转换为带颜色与样式的 WPF Run 列表，可直接加入 MyListItem.Inlines。
    ''' 完整支持对照表中的 §0-§f 十六色，以及 §k 混淆、§l 粗体、§m 删除线、§n 下划线、§o 斜体、§r 重置；
    ''' 注：表中列出的背景色是 ANSI 终端的等效配色，Minecraft Java 版 § 代码本身只设置前景色与文字格式。</summary>
    Public Function MinecraftRuns(Text As String) As List(Of Run)
        Dim Result As New List(Of Run)
        If String.IsNullOrEmpty(Text) Then Return Result
        Dim Current As New Run With {.Text = ""}
        Dim CurrentColor As Color? = Nothing
        Dim Bold As Boolean = False, Italic As Boolean = False, Underline As Boolean = False, Strike As Boolean = False, Obfuscate As Boolean = False
        Dim I As Integer = 0
        While I < Text.Length
            If Text(I) = "§"c AndAlso I + 1 < Text.Length Then
                Dim C = Char.ToLowerInvariant(Text(I + 1))
                If IsMinecraftFormatCode(C) Then
                    If Current.Text.Length > 0 Then
                        ApplyMinecraftStyle(Current, CurrentColor, Bold, Italic, Underline, Strike, Obfuscate)
                        Result.Add(Current)
                        Current = New Run With {.Text = ""}
                    End If
                    If MinecraftColors.ContainsKey(C) Then
                        CurrentColor = MinecraftColors(C)
                    Else
                        Select Case C
                            Case "k"c : Obfuscate = True
                            Case "l"c : Bold = True
                            Case "m"c : Strike = True
                            Case "n"c : Underline = True
                            Case "o"c : Italic = True
                            Case "r"c
                                CurrentColor = Nothing
                                Bold = False : Italic = False : Underline = False : Strike = False : Obfuscate = False
                        End Select
                    End If
                    I += 2
                    Continue While
                End If
            End If
            Current.Text &= Text(I)
            I += 1
        End While
        If Current.Text.Length > 0 Then
            ApplyMinecraftStyle(Current, CurrentColor, Bold, Italic, Underline, Strike, Obfuscate)
            Result.Add(Current)
        End If
        Return Result
    End Function

    Private Sub ApplyMinecraftStyle(TxtRun As Run, ColorValue As Color?, Bold As Boolean, Italic As Boolean, Underline As Boolean, Strike As Boolean, Obfuscate As Boolean)
        '只有受 § 格式代码影响的片段才使用 Minecraft 像素字体；
        '§r 之后的纯文本片段不设置这些属性，完全恢复启动器默认字体与字重，不受前面代码干扰
        If ColorValue.HasValue OrElse Bold OrElse Italic OrElse Underline OrElse Strike OrElse Obfuscate Then
            TxtRun.FontFamily = MinecraftFont
            TxtRun.FontSize = 12
            TxtRun.FontWeight = If(Bold, FontWeights.Bold, FontWeights.Normal)
        End If
        If ColorValue.HasValue Then TxtRun.Foreground = New SolidColorBrush(ColorValue.Value)
        If Bold Then TxtRun.FontWeight = FontWeights.Bold
        If Italic Then TxtRun.FontStyle = FontStyles.Italic
        If Underline OrElse Strike Then
            Dim Decos As New TextDecorationCollection()
            If Underline Then Decos.Add(TextDecorations.Underline)
            If Strike Then Decos.Add(TextDecorations.Strikethrough)
            TxtRun.TextDecorations = Decos
        End If
        If Obfuscate Then
            Dim Source = TxtRun.Text
            RegisterObfuscated(TxtRun, Source)
            TxtRun.Text = ObfuscateText(Source)
        End If
    End Sub

#Region "§k 混淆（随机乱码）动态渲染与 Minecraft 像素字体"

    ''' <summary>Minecraft 风格像素字体（Ark Pixel 12px Mono zh-Hans OTF 轮廓版，SIL OFL 1.1，含简体中文），用于渲染带 § 代码的名称。</summary>
    Private CachedMinecraftFont As FontFamily = Nothing
    Public ReadOnly Property MinecraftFont As FontFamily
        Get
            If CachedMinecraftFont Is Nothing Then
                CachedMinecraftFont = New FontFamily("pack://application:,,,/Resources/#Ark Pixel 12px Mono zh-Hans")
            End If
            Return CachedMinecraftFont
        End Get
    End Property

    ''' <summary>游戏同款 1px 右下黑色文字阴影，让 §e/§f 等浅色在浅色主题下也清晰可读。</summary>
    Public Function MinecraftTitleShadow() As System.Windows.Media.Effects.Effect
        Return New System.Windows.Media.Effects.DropShadowEffect With {
            .Color = Colors.Black, .BlurRadius = 0, .ShadowDepth = 1, .Direction = 45, .Opacity = 0.85}
    End Function

    Private Const ObfuscateChars As String = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!#$%&()*+,-./:;<=>?@[]^_{|}~"
    Private ReadOnly ObfuscateRandom As New Random()
    '列表强引用条目，条目仅弱引用 Run，避免条目本身被 GC 回收导致 §k 动画静止
    Private ReadOnly ObfuscateEntries As New List(Of ObfuscateEntry)
    Private ObfuscateTimer As DispatcherTimer = Nothing

    Private Class ObfuscateEntry
        Public Source As String = ""
        Public Target As WeakReference(Of Run) = Nothing
    End Class

    ''' <summary>按 Minecraft 的等宽规则生成混淆乱码：全角/中文字符占两个像素字符宽度，ASCII 占一个，避免中文被替换后宽度腰斩。</summary>
    Private Function ObfuscateText(Source As String) As String
        Dim Sb As New StringBuilder(Source.Length * 2)
        For Each Ch As Char In Source
            Dim Width As Integer = If(AscW(Ch) > &HFF, 2, 1)
            For N = 1 To Width
                Sb.Append(ObfuscateChars(ObfuscateRandom.Next(ObfuscateChars.Length)))
            Next
        Next
        Return Sb.ToString()
    End Function

    Private Sub RegisterObfuscated(Target As Run, Source As String)
        ObfuscateEntries.Add(New ObfuscateEntry With {.Source = Source, .Target = New WeakReference(Of Run)(Target)})
        If ObfuscateTimer Is Nothing Then
            ObfuscateTimer = New DispatcherTimer(DispatcherPriority.Background) With {.Interval = TimeSpan.FromMilliseconds(100)}
            AddHandler ObfuscateTimer.Tick, AddressOf ObfuscateTick
            ObfuscateTimer.Start()
        End If
    End Sub

    Private Sub ObfuscateTick(sender As Object, e As EventArgs)
        For I = ObfuscateEntries.Count - 1 To 0 Step -1
            Dim Entry = ObfuscateEntries(I)
            Dim RunObj As Run = Nothing
            If Not Entry.Target.TryGetTarget(RunObj) OrElse RunObj.Parent Is Nothing Then
                ObfuscateEntries.RemoveAt(I)
            Else
                RunObj.Text = ObfuscateText(Entry.Source)
            End If
        Next
        If ObfuscateEntries.Count = 0 AndAlso ObfuscateTimer IsNot Nothing Then
            ObfuscateTimer.Stop()
            RemoveHandler ObfuscateTimer.Tick, AddressOf ObfuscateTick
            ObfuscateTimer = Nothing
        End If
    End Sub

#End Region

#End Region

#Region "level.dat（GZip + NBT）精简解析"

    Private Class NbtReader
        Private ReadOnly Data As Byte()
        Private Pos As Integer = 0
        ''' <summary>解析过程中发现的游戏版本名（Data.Version.Name）。</summary>
        Public GameVersion As String = ""

        Public Sub New(Bytes As Byte())
            Data = Bytes
        End Sub

        Friend Function ReadByte() As Byte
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

        Friend Function ReadString() As String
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

        ''' <summary>解析 Version 复合标签，提取 Name（游戏版本名）。</summary>
        Private Function ReadVersionCompound(Optional Depth As Integer = 0) As String
            If Depth > 32 Then Throw New Exception("NBT 嵌套层级过深")
            Dim VersionName As String = ""
            While True
                Dim TagType = ReadByte()
                If TagType = 0 Then Exit While
                Dim Key = ReadString()
                If TagType = 8 AndAlso Key = "Name" Then
                    VersionName = ReadString()
                Else
                    SkipPayload(TagType, Depth + 1)
                End If
            End While
            Return VersionName
        End Function

        ''' <summary>解析复合标签，提取 LevelName、Icon、LastPlayed、Version.Name，并递归进入 Data 子复合标签。</summary>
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
                ElseIf TagType = 10 AndAlso Key = "Version" Then
                    Dim VersionName = ReadVersionCompound(Depth + 1)
                    If Not String.IsNullOrEmpty(VersionName) Then GameVersion = VersionName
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

    ''' <summary>读取 level.dat（gzip 压缩的 NBT），返回地图名、图标 PNG 字节、最后游玩时间和游戏版本名。</summary>
    Private Function ReadLevelDat(LevelDatPath As String) As (Name As String, Icon As Byte(), LastPlayed As Long, GameVersion As String)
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
        Dim Parsed = Reader.ReadCompound()
        Return (Parsed.Name, Parsed.Icon, Parsed.LastPlayed, Reader.GameVersion)
    End Function

#End Region

End Module
