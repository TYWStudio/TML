Public Class PageInstanceJavaWorld
    Implements IRefreshable

    '没有自定义图标时显示的默认地图图标
    Private Const DefaultMapLogo As String = "M20.5 3l-.16.03L15 5.1 9 3 3.38 4.9c-.22.07-.38.25-.38.48V21c0 .28.22.5.5.5l.16-.03L9 19.5l6 2.1 5.62-1.9c.22-.07.38-.25.38-.48V3.5c0-.28-.22-.5-.5-.5zM15 19l-6-2.11V5l6 2.11V19z"
    '「打开」播放三角图标
    Private Const PlayMapLogo As String = "M256 128L896 512 256 896Z"

    Private ReadOnly Property Instance As McInstance
        Get
            Return PageInstanceLeft.Instance
        End Get
    End Property

    Private Sub PageLoaded() Handles Me.Loaded
        If Instance Is Nothing OrElse Instance.IsBedrock Then Return
        AniControlEnabled += 1
        Try
        LabNote.Text = "自动跟随版本隔离：未开启版本隔离时读取 .minecraft\saves 根文件夹，开启版本隔离时读取该版本文件夹内的 saves（与其他版本相互独立）。" & vbCrLf &
                       "点击地图右侧的「打开」按钮即可启动当前版本并自动进入该地图（23w14a 及以上版本直达，旧版本会自动把该地图置顶到单人游戏列表首位）；也可以导入 .zip 地图压缩包或包含 level.dat 的地图文件夹，或直接把压缩包或文件夹拖进本页面导入（单地图导入时可自定义名称，支持 § 颜色与格式代码）；还可以把地图导出为 .zip 备份并查看实时进度；搜索支持地图名、文件夹、路径、版本、大小与日期，地图名称中的 §0-§f 颜色及 §k/§l/§m/§n/§o/§r 格式代码会自动渲染，图标取自 level.dat 中的 Icon 数据。"
        Finally
            AniControlEnabled -= 1
        End Try
        SetupDragDrop()
        ReloadList()
    End Sub

    Public Sub ReloadList()
        If Instance Is Nothing OrElse Instance.IsBedrock Then Return
        Dim TargetInstance = Instance
        RunInNewThread(
            Sub()
                Try
                    Dim Items = ModJavaWorld.JavaWorldList(TargetInstance)
                    RunInUi(Sub() RenderList(Items))
                Catch ex As Exception
                    Logger.Error(ex, "加载 Java 版地图列表失败")
                    RunInUi(Sub() Hint("加载地图列表失败：" & ex.Message, HintType.Red))
                End Try
            End Sub, "Java World List")
    End Sub

    '当前版本加载到的全部地图，搜索时在此基础上过滤
    Private AllWorlds As New List(Of ModJavaWorld.JavaWorldInfo)
    '最近一次导入任务的结果，供任务完成提示读取
    Private ImportLastResult As (Imported As Integer, Failed As Integer) = (0, 0)

    Private Sub RenderList(Items As List(Of ModJavaWorld.JavaWorldInfo))
        AllWorlds = Items
        RenderFilteredList()
    End Sub

    Private Sub RenderFilteredList()
        PanList.Children.Clear()
        Dim Keyword As String = If(TextSearch IsNot Nothing, TextSearch.Text, "")
        Dim Items = AllWorlds.Where(Function(w) ModJavaWorld.JavaWorldMatches(w, Keyword)).ToList()
        '没有地图时只显示「尚未导入地图」卡片，避免上方操作栏、说明文字与空状态卡片重叠
        Dim HideManage As Boolean = (AllWorlds.Count = 0 AndAlso String.IsNullOrWhiteSpace(Keyword))
        PanManage.Visibility = If(HideManage, Visibility.Collapsed, Visibility.Visible)
        If Not Items.Any Then
            PanListBack.Visibility = Visibility.Collapsed
            LabNote.Visibility = Visibility.Collapsed
            PanEmpty.Visibility = Visibility.Visible
            LabEmptyTitle.Text = If(String.IsNullOrWhiteSpace(Keyword), "尚未导入地图", "没有找到匹配的地图")
            LabEmptyDesc.Text = If(String.IsNullOrWhiteSpace(Keyword),
                                   "你可以导入 .zip 格式的地图压缩包，或直接导入包含 level.dat 的地图文件夹，也可以直接把它们拖进本页面；导入后会出现在游戏的「世界」列表里。",
                                   "试试其他关键词，或清空搜索框以显示全部地图。搜索范围包括地图名称、文件夹名、路径、游戏版本、大小与最后游玩时间。")
            LabSearchCount.Text = If(AllWorlds.Count = 0, "", $"0 / {AllWorlds.Count}")
            Return
        End If
        PanEmpty.Visibility = Visibility.Collapsed
        PanListBack.Visibility = Visibility.Visible
        LabNote.Visibility = Visibility.Visible
        LabSearchCount.Text = If(String.IsNullOrWhiteSpace(Keyword), $"共 {AllWorlds.Count} 个地图", $"匹配 {Items.Count} / {AllWorlds.Count} 个地图")
        For Each World In Items
            Dim InfoText As New List(Of String) From {FormatSize(World.Size)}
            If World.Modified > New Date(2000, 1, 1) Then InfoText.Add("最后游玩 " & World.Modified.ToString("yyyy-MM-dd HH:mm"))
            If World.DisplayName <> World.FolderName Then InfoText.Add(World.FolderName)
            If Not String.IsNullOrEmpty(World.GameVersion) Then InfoText.Add(World.GameVersion)
            Dim Item As New MyListItem With {
                .Title = "",
                .ToolTip = World.DisplayName,
                .Info = String.Join(" · ", InfoText),
                .Type = MyListItem.CheckType.Clickable,
                .Height = 48,
                .Logo = If(World.Icon, DefaultMapLogo)
            }
            '§ 格式段落使用 Minecraft 像素字体（见 MinecraftRuns），并加游戏同款 1px 黑色阴影保证浅色可读；
            '§r 之后的片段不套用任何字体与格式，保持启动器默认样式
            If World.Name IsNot Nothing AndAlso World.Name.Contains("§"c) Then
                Item.TitleEffect = ModJavaWorld.MinecraftTitleShadow()
            End If
            '将 § 颜色及 §k/§l/§m/§n/§o/§r 格式代码完整渲染（§k 动态混淆，不显示原始 § 字符）
            Item.Inlines.Clear()
            For Each TxtRun In ModJavaWorld.MinecraftRuns(World.Name)
                Item.Inlines.Add(TxtRun)
            Next
            Dim Target As ModJavaWorld.JavaWorldInfo = World
            Dim BtnPlay As New MyIconButton With {.Logo = PlayMapLogo, .LogoScale = 1.0, .Height = 24, .Width = 24, .ToolTip = "打开：启动游戏并直接进入此地图"}
            AddHandler BtnPlay.Click, Sub() PlayWorld(Target)
            Dim BtnExport As New MyIconButton With {.Logo = Logo.IconButtonSave, .LogoScale = 1.1, .Height = 24, .Width = 24, .ToolTip = "导出地图 zip"}
            AddHandler BtnExport.Click, Sub() ExportWorld(Target)
            Dim BtnOpenFolder As New MyIconButton With {.Logo = Logo.IconButtonOpen, .LogoScale = 1.1, .Height = 24, .Width = 24, .ToolTip = "打开文件夹"}
            AddHandler BtnOpenFolder.Click, Sub() OpenWorldFolder(Target)
            Dim BtnDel As New MyIconButton With {.Logo = Logo.IconButtonDelete, .LogoScale = 1.1, .Height = 24, .Width = 24, .ToolTip = "删除地图"}
            AddHandler BtnDel.Click, Sub() DeleteWorld(Target)
            Item.Buttons = {BtnPlay, BtnExport, BtnOpenFolder, BtnDel}
            AddHandler Item.Click, Sub(SenderObj, ClickArgs)
                                       '命中行内图标按钮时不重复弹出地图操作菜单
                                       Dim Hit As System.Windows.DependencyObject = Item.InputHitTest(ClickArgs.GetPosition(Item))
                                       While Hit IsNot Nothing
                                           If TypeOf Hit Is MyIconButton Then Return
                                           Hit = System.Windows.Media.VisualTreeHelper.GetParent(Hit)
                                       End While
                                       Dim Msg As String = $"地图：{Target.DisplayName}" & vbCrLf &
                                                           $"大小：{FormatSize(Target.Size)}" & If(Target.Modified > New Date(2000, 1, 1),
                                                                                              "，最后游玩：" & Target.Modified.ToString("yyyy-MM-dd HH:mm"), "") & vbCrLf & vbCrLf &
                                                           "点击「打开」将启动当前游戏版本并自动进入该地图；也可以导出为 .zip 备份。"
                                       Select Case MyMsgBox(Msg, "地图操作", "打开", "导出 zip", "取消")
                                           Case 1
                                               PlayWorld(Target)
                                           Case 2
                                               ExportWorld(Target)
                                       End Select
                                   End Sub
            PanList.Children.Add(Item)
        Next
    End Sub

    Private Shared Function FormatSize(Size As Long) As String
        If Size >= 1024L * 1024L Then Return (Size / 1024.0 / 1024.0).ToString("0.0") & " MB"
        If Size >= 1024 Then Return (Size / 1024.0).ToString("0") & " KB"
        Return Size & " B"
    End Function

    Private Sub TextSearch_TextChanged(sender As Object, e As System.Windows.Controls.TextChangedEventArgs) Handles TextSearch.TextChanged
        RenderFilteredList()
    End Sub

    ''' <summary>把一个地图导出为 .zip 备份，压缩包内以地图文件夹为根目录，可用「导入地图」导回。
    ''' 与整合包导出一致，使用任务管理加载器显示右下角任务提示与实时进度。</summary>
    Private Sub ExportWorld(World As ModJavaWorld.JavaWorldInfo)
        If World Is Nothing Then Return
        Dim SafeName As String = World.FolderName
        If String.IsNullOrWhiteSpace(SafeName) Then SafeName = "JavaWorld"
        For Each InvalidChar In IO.Path.GetInvalidFileNameChars()
            SafeName = SafeName.Replace(InvalidChar, "_")
        Next
        Dim Target As String = Dialogs.SaveFile("导出地图 zip", SafeName & ".zip",
                                                filter:={("zip", "Java 版地图压缩包")})
        If String.IsNullOrEmpty(Target) Then Return
        Dim TargetWorld = World
        Dim TargetInstance = Instance
        Dim LoaderName As String = "导出地图：" & World.DisplayName
        Dim ExportTask As New LoaderTask(Of Object, Object)(LoaderName,
            Sub(Task As LoaderTask(Of Object, Object))
                ModJavaWorld.JavaWorldExport(TargetWorld, TargetInstance, Target,
                                             Sub(P) Task.Progress = P,
                                             Function() Task.State = LoadState.Canceled)
            End Sub) With {.ProgressWeight = 1}
        Dim MainLoader As New LoaderCombo(Of String)(LoaderName, {ExportTask}) With {.OnStateChanged = AddressOf LoaderStateChangedHintOnly}
        MainLoader.Start()
        LoaderTaskbarAdd(MainLoader)
        FrmMain.BtnExtraDownload.ShowRefresh()
        FrmMain.BtnExtraDownload.Ribble()
        FrmMain.PageChange(FormMain.PageType.TaskManager)
    End Sub

    ''' <summary>启动当前版本并自动打开指定地图。
    ''' 23w14a 及以上版本使用官方 --quickPlaySingleplayer 参数直达；
    ''' 旧版本无法命令行指定存档，先把 level.dat 的 LastPlayed 置为最新，使其排在单人游戏列表第一项，再启动游戏。</summary>
    Private Sub PlayWorld(World As ModJavaWorld.JavaWorldInfo)
        If World Is Nothing OrElse Instance Is Nothing Then Return
        Dim TargetInstance = Instance
        If TargetInstance.ReleaseTime <= New Date(2023, 4, 4) Then
            Try
                ModJavaWorld.JavaWorldTouchLastPlayed(World.Path)
            Catch ex As Exception
                Logger.Warn(ex, "置顶地图 LastPlayed 失败：" & World.FolderName)
            End Try
        End If
        Hint($"正在启动 {TargetInstance.Name} 并打开地图「{World.DisplayName}」……", HintType.Blue)
        McLaunchStart(New McLaunchOptions With {
            .Instance = TargetInstance,
            .WorldFolder = World.FolderName
        })
    End Sub

    Private Sub OpenWorldFolder(World As ModJavaWorld.JavaWorldInfo)
        Try
            StartProcess("explorer.exe", """" & World.Path & """")
        Catch ex As Exception
            Logger.Error(ex, "打开地图文件夹失败")
            Hint("打开文件夹失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub DeleteWorld(World As ModJavaWorld.JavaWorldInfo)
        If MyMsgBox($"确定要删除地图「{World.DisplayName}」吗？" & vbCrLf & vbCrLf &
                    "地图文件会从当前版本的 saves 文件夹中彻底删除，无法恢复。", "删除地图", "删除", "取消", IsWarn:=True) <> 1 Then Return
        Try
            ModJavaWorld.JavaWorldDelete(World, Instance)
            Hint("已删除 " & World.DisplayName, HintType.Green)
        Catch ex As Exception
            Logger.Error(ex, "删除 Java 版地图失败")
            Hint("删除失败：" & ex.Message, HintType.Red)
        End Try
        ReloadList()
    End Sub

    Private Sub BtnOpen_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOpen.Click, BtnHintOpen.Click
        Try
            Dim Folder = ModJavaWorld.JavaWorldFolder(Instance)
            If Not DirectoryUtils.Exists(Folder) Then Directory.CreateDirectory(Folder)
            StartProcess("explorer.exe", """" & Folder.TrimEnd("\"c) & """")
        Catch ex As Exception
            Logger.Error(ex, "打开 Java 版地图文件夹失败")
            Hint("打开文件夹失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    ''' <summary>单地图导入前询问自定义名称（支持 § 颜色与格式代码）。返回 Nothing 且 ShouldImport=False 表示用户取消导入。</summary>
    Private Function AskImportName(Source As String, IsArchive As Boolean, ByRef ShouldImport As Boolean) As String
        ShouldImport = True
        Dim Probe = ModJavaWorld.JavaWorldProbeImport(Source, IsArchive)
        If Probe.WorldCount <> 1 Then Return Nothing '批量导入多个地图时不逐个询问
        Dim DefaultName As String = Probe.DefaultName
        Dim Input = MyMsgBoxInput("设置地图名称",
                                  "请输入导入后的地图名称，支持 § 颜色与格式代码（如 §a我的世界 §l· §b生存）。" & vbCrLf &
                                  "直接点击「确定」使用默认地图名；清空输入框则不修改名称。",
                                  DefaultName, , "支持 §0-§f 颜色与 §k/§l/§m/§n/§o/§r 格式")
        If Input Is Nothing Then
            ShouldImport = False
            Return Nothing
        End If
        Dim Cleaned As String = Input.Replace(vbCrLf, " ").Replace(vbLf, " ").Replace(vbCr, " ").Trim()
        If String.IsNullOrWhiteSpace(Cleaned) OrElse Cleaned = DefaultName Then Return Nothing
        Return Cleaned
    End Function

    ''' <summary>导入任务状态变化：成功时提示并自动刷新地图列表，与整合包/导出任务的右下角提示保持一致。</summary>
    Private Sub ImportStateChanged(Loader As LoaderBase)
        RunInUi(
            Sub()
                Select Case Loader.State
                    Case LoadState.Finished
                        Hint($"导入地图成功：{ImportLastResult.Imported} 个" & If(ImportLastResult.Failed > 0, $"，另有 {ImportLastResult.Failed} 个失败（详见日志）", "") & "，已进入当前版本的「世界」列表", HintType.Green)
                        ReloadList()
                    Case LoadState.Failed
                        Hint("导入地图失败：" & If(Loader.Error Is Nothing, "未知错误", Loader.Error.GetDisplay(False)), HintType.Red)
                    Case LoadState.Canceled
                        Hint("导入地图已取消", HintType.Blue)
                End Select
            End Sub)
    End Sub

    ''' <summary>启动地图导入任务：右下角任务提示 + 任务管理页实时进度，完成后提示成功并刷新页面。</summary>
    ''' <param name="Archives">待导入的 .zip 地图压缩包</param>
    ''' <param name="Folders">待导入的地图文件夹</param>
    Private Sub StartImportTask(LoaderName As String, Archives As String(), Folders As String(), NewName As String)
        Dim TargetInstance = Instance
        Dim ArchiveCount As Integer = If(Archives Is Nothing, 0, Archives.Length)
        Dim FolderCount As Integer = If(Folders Is Nothing, 0, Folders.Length)
        Dim TotalCount As Double = Math.Max(1, ArchiveCount + FolderCount)
        ImportLastResult = (0, 0)
        Dim ImportTask As New LoaderTask(Of Object, Object)(LoaderName,
            Sub(Task As LoaderTask(Of Object, Object))
                Dim ProgressCb As Action(Of Double) = Sub(P) Task.Progress = P
                Dim CancelCb As Func(Of Boolean) = Function() Task.State = LoadState.Canceled
                Dim ArchiveResult As (Imported As Integer, Failed As Integer) = (0, 0)
                Dim FolderResult As (Imported As Integer, Failed As Integer) = (0, 0)
                If ArchiveCount > 0 Then
                    ArchiveResult = ModJavaWorld.JavaWorldImportArchives(Archives, TargetInstance, NewName,
                        Sub(P) ProgressCb(P * ArchiveCount / TotalCount), CancelCb)
                End If
                If FolderCount > 0 Then
                    FolderResult = ModJavaWorld.JavaWorldImportFolders(Folders, TargetInstance, If(ArchiveCount > 0, Nothing, NewName),
                        Sub(P) ProgressCb((ArchiveCount + P * FolderCount) / TotalCount), CancelCb)
                End If
                ImportLastResult = (ArchiveResult.Imported + FolderResult.Imported, ArchiveResult.Failed + FolderResult.Failed)
                If ImportLastResult.Imported = 0 AndAlso ImportLastResult.Failed > 0 Then
                    Throw New Exception("导入失败，请查看日志了解具体原因")
                End If
            End Sub) With {.ProgressWeight = 1}
        Dim MainLoader As New LoaderCombo(Of String)(LoaderName, {ImportTask}) With {.OnStateChanged = AddressOf ImportStateChanged}
        MainLoader.Start()
        LoaderTaskbarAdd(MainLoader)
        FrmMain.BtnExtraDownload.ShowRefresh()
        FrmMain.BtnExtraDownload.Ribble()
        FrmMain.PageChange(FormMain.PageType.TaskManager)
    End Sub

    Private Sub BtnImport_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnImport.Click, BtnHintImport.Click
        Dim Files = Dialogs.SelectFile("选择要导入的 Java 版地图", True,
                                       filter:={({"zip"}, "Java 版地图压缩包 (.zip)")})
        If Files Is Nothing OrElse Not Files.Any Then Return
        Dim FileList As String() = Files.ToArray()
        Dim NewName As String = Nothing
        If FileList.Length = 1 Then
            Dim ShouldImport As Boolean = True
            NewName = AskImportName(FileList(0), True, ShouldImport)
            If Not ShouldImport Then Return
        End If
        StartImportTask("导入地图：" & IO.Path.GetFileName(FileList(0)) & If(FileList.Length > 1, $" 等 {FileList.Length} 个", ""), FileList, Nothing, NewName)
    End Sub

    Private Sub BtnImportFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnImportFolder.Click, BtnHintImportFolder.Click
        Dim Folders = Dialogs.SelectFolder("选择要导入的地图文件夹（需包含 level.dat）", True)
        If Folders Is Nothing OrElse Not Folders.Any Then Return
        Dim FolderList As String() = Folders.ToArray()
        Dim NewName As String = Nothing
        If FolderList.Length = 1 Then
            Dim ShouldImport As Boolean = True
            NewName = AskImportName(FolderList(0), False, ShouldImport)
            If Not ShouldImport Then Return
        End If
        StartImportTask("导入地图：" & IO.Path.GetFileName(FolderList(0).TrimEnd("\"c)) & If(FolderList.Length > 1, $" 等 {FolderList.Length} 个", ""), Nothing, FolderList, NewName)
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        ReloadList()
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        ReloadList()
    End Sub

#Region "拖拽导入"

    Private IsDragDropSetup As Boolean = False
    '拖拽过程中 DragOver 会频繁触发，缓存每个来源的探测结果避免反复解压 zip
    Private ReadOnly DropProbeCache As New Dictionary(Of String, Boolean)(StringComparer.OrdinalIgnoreCase)

    '用 FindName 取提示层，不直接依赖 XAML 生成的字段（离线兜底编译时用的是预生成 g.vb）
    Private _dropHint As Border = Nothing
    Private ReadOnly Property DropHint As Border
        Get
            If _dropHint Is Nothing Then _dropHint = TryCast(FindName("PanDropHint"), Border)
            Return _dropHint
        End Get
    End Property

    Private Sub SetDropHint(Visible As Boolean)
        If DropHint Is Nothing Then Return
        DropHint.Visibility = If(Visible, Visibility.Visible, Visibility.Collapsed)
    End Sub

    Private Sub SetupDragDrop()
        If IsDragDropSetup Then Return
        IsDragDropSetup = True
        '窗口级 FormMain 也注册了拖放（DragEnter/DragOver 带 handledEventsToo:=True）。
        '这里先处理并把 e.Handled 置为 True、Effects 设为 Copy，窗口的 HandleDrag 会直接放行；
        'Drop 是普通 Handles，Handled=True 后不会再落到 FileDrag 里被当成整合包/Mod 安装。
        System.Windows.DragDrop.AddDragEnterHandler(Me, New System.Windows.DragEventHandler(AddressOf World_DragEnter))
        System.Windows.DragDrop.AddDragOverHandler(Me, New System.Windows.DragEventHandler(AddressOf World_DragOver))
        System.Windows.DragDrop.AddDragLeaveHandler(Me, New System.Windows.DragEventHandler(AddressOf World_DragLeave))
        System.Windows.DragDrop.AddDropHandler(Me, New System.Windows.DragEventHandler(AddressOf World_Drop))
    End Sub

    Private Shared Function GetDropFiles(Data As System.Windows.IDataObject) As String()
        Try
            If Data Is Nothing OrElse Not Data.GetDataPresent(System.Windows.DataFormats.FileDrop) Then Return Nothing
            Return TryCast(Data.GetData(System.Windows.DataFormats.FileDrop), String())
        Catch ex As Exception
            Logger.Warn(ex, "读取拖入的地图文件失败")
            Return Nothing
        End Try
    End Function

    Private Function CachedProbe(Source As String, Probe As Func(Of Boolean)) As Boolean
        Dim Key As String = Source
        Try
            If IO.Directory.Exists(Source) Then
                Key &= "|D|" & IO.Directory.GetLastWriteTimeUtc(Source).Ticks.ToString()
            Else
                Dim F As New IO.FileInfo(Source)
                Key &= "|F|" & F.Length.ToString() & "|" & F.LastWriteTimeUtc.Ticks.ToString()
            End If
        Catch
        End Try
        SyncLock DropProbeCache
            If DropProbeCache.Count > 200 Then DropProbeCache.Clear()
            Dim Result As Boolean
            If Not DropProbeCache.TryGetValue(Key, Result) Then
                Try
                    Result = Probe()
                Catch ex As Exception
                    Logger.Warn(ex, "探测拖入的地图失败：" & Source)
                    Result = False
                End Try
                DropProbeCache(Key) = Result
            End If
            Return Result
        End SyncLock
    End Function

    Private Function IsWorldArchive(Source As String) As Boolean
        If String.IsNullOrWhiteSpace(Source) Then Return False
        If Not String.Equals(IO.Path.GetExtension(Source), ".zip", StringComparison.OrdinalIgnoreCase) Then Return False
        If Not IO.File.Exists(Source) Then Return False
        Return CachedProbe(Source,
                           Function()
                               Dim Probe = ModJavaWorld.JavaWorldProbeImport(Source, True)
                               Return Probe.WorldCount > 0
                           End Function)
    End Function

    Private Function IsWorldFolder(Source As String) As Boolean
        If String.IsNullOrWhiteSpace(Source) Then Return False
        If Not IO.Directory.Exists(Source) Then Return False
        Return CachedProbe(Source,
                           Function()
                               Dim Probe = ModJavaWorld.JavaWorldProbeImport(Source, False)
                               Return Probe.WorldCount > 0
                           End Function)
    End Function

    Private Sub SplitWorldDrops(Files As String(), ByRef Archives As List(Of String), ByRef Folders As List(Of String))
        Archives = New List(Of String)()
        Folders = New List(Of String)()
        If Files Is Nothing Then Return
        For Each Source In Files
            If String.IsNullOrWhiteSpace(Source) Then Continue For
            If IsWorldArchive(Source) Then
                Archives.Add(Source)
            ElseIf IsWorldFolder(Source) Then
                Folders.Add(Source)
            End If
        Next
    End Sub

    Private Sub World_DragEnter(sender As Object, e As System.Windows.DragEventArgs)
        World_DragOver(sender, e)
    End Sub

    Private Sub World_DragOver(sender As Object, e As System.Windows.DragEventArgs)
        Dim Archives As List(Of String) = Nothing, Folders As List(Of String) = Nothing
        SplitWorldDrops(GetDropFiles(e.Data), Archives, Folders)
        If Archives.Count > 0 OrElse Folders.Count > 0 Then
            e.Effects = System.Windows.DragDropEffects.Copy
            SetDropHint(True)
        Else
            '不是地图文件时不拦截，交还窗口按整合包/Mod/拓展等原有拖放逻辑处理
            e.Effects = System.Windows.DragDropEffects.None
            SetDropHint(False)
        End If
        e.Handled = True
    End Sub

    Private Sub World_DragLeave(sender As Object, e As System.Windows.DragEventArgs)
        '在页面内部各子控件之间移动时也会触发 DragLeave，只有真正移出页面才收起提示
        Dim Pos As System.Windows.Point = e.GetPosition(Me)
        If Pos.X < 0 OrElse Pos.Y < 0 OrElse Pos.X > ActualWidth OrElse Pos.Y > ActualHeight Then
            SetDropHint(False)
        End If
    End Sub

    Private Sub World_Drop(sender As Object, e As System.Windows.DragEventArgs)
        SetDropHint(False)
        Dim Files = GetDropFiles(e.Data)
        Dim Archives As List(Of String) = Nothing, Folders As List(Of String) = Nothing
        SplitWorldDrops(Files, Archives, Folders)
        If Archives.Count = 0 AndAlso Folders.Count = 0 Then Return
        e.Handled = True
        e.Effects = System.Windows.DragDropEffects.Copy
        ImportDroppedWorlds(Archives.ToArray(), Folders.ToArray(), If(Files Is Nothing, 0, Files.Length))
    End Sub

    Private Sub ImportDroppedWorlds(Archives As String(), Folders As String(), DroppedCount As Integer)
        Dim Total As Integer = Archives.Length + Folders.Length
        If Total = 0 Then Return
        If DroppedCount > Total Then Hint($"已忽略 {DroppedCount - Total} 个非地图文件", Log:=False)
        Dim FirstSource As String = If(Archives.Length > 0, Archives(0), Folders(0))
        Dim IsFirstArchive As Boolean = (Archives.Length > 0)
        Dim NewName As String = Nothing
        If Total = 1 Then
            Dim ShouldImport As Boolean = True
            NewName = AskImportName(FirstSource, IsFirstArchive, ShouldImport)
            If Not ShouldImport Then Return
        End If
        Dim DisplayName As String = If(IsFirstArchive, IO.Path.GetFileNameWithoutExtension(FirstSource), IO.Path.GetFileName(FirstSource.TrimEnd("\"c)))
        StartImportTask("导入地图：" & DisplayName & If(Total > 1, $" 等 {Total} 个", ""), Archives, Folders, NewName)
    End Sub

    ''' <summary>管理员权限下窗口走 DragHelper（WM_DROPFILES），绕过 WPF 拖拽路由；由此入口把地图拖入交给本页处理。</summary>
    Friend Function HandleFileDrop(FilePathList As IEnumerable(Of String)) As Boolean
        If FilePathList Is Nothing Then Return False
        Dim Files = FilePathList.ToArray()
        Dim Archives As List(Of String) = Nothing, Folders As List(Of String) = Nothing
        SplitWorldDrops(Files, Archives, Folders)
        If Archives.Count = 0 AndAlso Folders.Count = 0 Then Return False
        Dim ArchiveArray = Archives.ToArray(), FolderArray = Folders.ToArray(), Count = Files.Length
        RunInUi(Sub() ImportDroppedWorlds(ArchiveArray, FolderArray, Count))
        Return True
    End Function

#End Region

End Class
