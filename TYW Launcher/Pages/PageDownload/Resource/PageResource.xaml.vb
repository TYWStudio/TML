Imports System.Windows.Markup

<ContentProperty("SearchTags")>
Public Class PageResource

#Region "属性"

    ''' <summary>
    ''' 用于 XAML 快速设置的 Tag 下拉框列表。
    ''' </summary>
    Public ReadOnly Property SearchTags As ItemCollection
        Get
            Return ComboSearchTag.Items
        End Get
    End Property

    ''' <summary>
    ''' 英文前后不含空格的可读资源类型名，例如 "Mod"、"整合包"。
    ''' </summary>
    Public Property TypeName As String
        Get
            Return _TypeName
        End Get
        Set(Value As String)
            If _TypeName = Value Then Return
            _TypeName = Value
            Loader.Name = $"社区资源获取：{Value}"
        End Set
    End Property
    Private _TypeName As String = ""

    ''' <summary>
    ''' 英文前后含一个空格的可读资源类型名，例如 " Mod "、"整合包"。
    ''' </summary>
    Public Property TypeNameSpaced As String
        Get
            Return _TypeNameSpaced
        End Get
        Set(Value As String)
            If _TypeNameSpaced = Value Then Return
            _TypeNameSpaced = Value
            If PanAlways IsNot Nothing Then PanAlways.Title = $"搜索{Value}"
            If Load IsNot Nothing Then Load.Text = $"正在获取{Value}列表"
        End Set
    End Property
    Private _TypeNameSpaced As String = ""

    ''' <summary>
    ''' 该页面对应的资源类型。
    ''' </summary>
    Public Property PageType As ResourceTypes
        Get
            Return _Type
        End Get
        Set(Value As ResourceTypes)
            If _Type = Value Then Return
            _Type = Value
            ApplyPageType()
        End Set
    End Property
    Private _Type As ResourceTypes = -1

    ''' <summary>
    ''' 将 PageType 应用到控件。XAML 属性可能在子控件创建前设置，因此需要在 Loaded 时补调用一次。
    ''' </summary>
    Private Sub ApplyPageType()
        If BtnSearchInstallModPack IsNot Nothing Then
            BtnSearchInstallModPack.Visibility = If(_Type = ResourceTypes.ModPack, Visibility.Visible, Visibility.Collapsed)
        End If
        '地图只支持 CurseForge 站内下载与 Modrinth 网页检索，隐藏 MC百科来源
        If _Type = ResourceTypes.Map AndAlso ComboSearchSource IsNot Nothing Then
            For Each Item As MyComboBoxItem In ComboSearchSource.Items.OfType(Of MyComboBoxItem).ToList()
                If Item.Tag IsNot Nothing AndAlso Val(Item.Tag.ToString()) = 4 Then
                    ComboSearchSource.Items.Remove(Item)
                    Exit For
                End If
            Next
        End If
    End Sub

#End Region

#Region "加载"

    ''' <summary>
    ''' 在切换到页面时，应自动将筛选项设置为与该目标 MC 版本和加载器相同。
    ''' </summary>
    Public Shared TargetInstance As McInstance = Nothing
    ''' <summary>
    ''' 在切换到该页面时自动设置的搜索框内的内容。
    ''' </summary>
    Public Shared TargetName As String = Nothing

    '在点击 MyResourceItem 时会获取 Loader 的输入，以使资源详情页面可以应用相同的筛选项
    Public Loader As LoaderTask(Of ResourceSearcher.SearchRequest, Integer) = ResourceSearcher.GetLoader(AddressOf LoaderInput)

    Private Sub PageResource_Loaded(sender As Object, e As EventArgs) Handles Me.Loaded
        Static IsFirstLoaded As Boolean = False
        '不知道从 Initialized 改成 Loaded 会不会有问题，但用 Initialized 会导致初始的筛选器修改被覆盖回默认值
        If TargetInstance IsNot Nothing Then
            '设置目标
            ResetFilter() '重置筛选器
            TextSearchVersion.Text = TargetInstance.Version.VanillaName
            Dim GetTargetItemByName =
            Function(Name As String) As MyComboBoxItem
                For Each Item As MyComboBoxItem In ComboSearchLoader.Items
                    If Item.Content = Name Then Return Item
                Next
                Return ComboSearchLoader.Items(0)
            End Function
            If TargetInstance.Version.ModLoaders.HasFlagF(ModLoaders.Forge) Then
                ComboSearchLoader.SelectedItem = GetTargetItemByName("Forge")
            ElseIf TargetInstance.Version.ModLoaders.HasFlagF(ModLoaders.Fabric) Then
                ComboSearchLoader.SelectedItem = GetTargetItemByName("Fabric")
            ElseIf TargetInstance.Version.ModLoaders.HasFlagF(ModLoaders.NeoForge) Then
                ComboSearchLoader.SelectedItem = GetTargetItemByName("NeoForge")
            End If
            TargetInstance = Nothing
            If TargetName IsNot Nothing Then
                TextSearchName.Text = TargetName
                TargetName = Nothing
            End If
            '如果已经完成请求，则重新开始
            If IsFirstLoaded Then StartNewSearch()
            ScrollToHome()
        End If
        '加载器初始化
        If IsFirstLoaded Then Return
        IsFirstLoaded = True
        '补齐 XAML 属性设置阶段可能尚未应用到控件的状态
        If _TypeNameSpaced <> "" Then
            PanAlways.Title = $"搜索{_TypeNameSpaced}"
            Load.Text = $"正在获取{_TypeNameSpaced}列表"
        End If
        ApplyPageType()
        UpdateSourceCards()
        CType(Parent, MyPageRight).PageLoaderInit(Load, PanLoad, PanContent, PanAlways, Loader, AddressOf Load_OnFinish, AddressOf LoaderInput)
        '将最高 Drop 加入筛选
        If AllDrops IsNot Nothing AndAlso AllDrops.First > 250 Then
            Dim HighestVersion As String = McVersion.DropToVersion(AllDrops.First)
            If CType(TextSearchVersion.Items(1), MyComboBoxItem).Content.ToString <> HighestVersion Then '0 是全部
                TextSearchVersion.Items.Insert(1, New MyComboBoxItem With {.Content = HighestVersion})
            End If
        End If
    End Sub
    Private Function LoaderInput() As ResourceSearcher.SearchRequest
        Dim Request As New ResourceSearcher.SearchRequest(PageType, Storage, (Page + 1) * PAGE_SIZE)
        Dim GameVersion As String = If(TextSearchVersion.Text = "全部 (也可自行输入)", Nothing,
            If(TextSearchVersion.Text.Contains(".") OrElse TextSearchVersion.Text.Contains("w"), TextSearchVersion.Text, Nothing))
        With Request
            .SearchText = TextSearchName.Text
            .GameVersion = GameVersion
            .Tag = ComboSearchTag.SelectedItem.Tag
            .ModLoaders = If(PageType = ResourceTypes.Mod, Val(ComboSearchLoader.SelectedItem.Tag), ModLoaders.None)
            .Sources = If(IsMcModSource(), ResourcePlatforms.Any,
                          If(PageType = ResourceTypes.Map, ResourcePlatforms.CurseForge,
                             CType(Val(ComboSearchSource.SelectedItem.Tag), ResourcePlatforms)))
        End With
        Return Request
    End Function

#End Region

    Public Storage As New ResourceSearcher.SearchResult
    ''' <summary>
    ''' 每页展示的结果数量。
    ''' </summary>
    Public Const PAGE_SIZE = 40
    Public Page As Integer = 0

    '结果 UI 化
    Private Sub Load_OnFinish()
        Try
            Logger.Info($"开始可视化{TypeNameSpaced}列表，已储藏 {Storage.Results.Count} 个结果，当前在第 {Page + 1} 页")
            '列表项
            PanProjects.Children.Clear()
            Dim Index As Integer = Math.Min(Page * PAGE_SIZE, Storage.Results.Count - 1)
            For Each Result In Storage.Results.GetRange(Index, Math.Min(Storage.Results.Count - Index, PAGE_SIZE))
                PanProjects.Children.Add(Result.ToResourceItem(
                    ShowMcVersionDesc:=Loader.Input.GameVersion Is Nothing,
                    ShowLoaderDesc:=Loader.Input.ModLoaders = ModLoaders.None AndAlso (PageType = ResourceTypes.Mod OrElse PageType = ResourceTypes.ModPack)))
            Next
            '页码
            CardPages.Visibility = If(Storage.Results.Count > 40 OrElse
                                      Storage.CurseForgeOffset < Storage.CurseForgeTotal OrElse Storage.ModrinthOffset < Storage.ModrinthTotal,
                                      Visibility.Visible, Visibility.Collapsed)
            LabPage.Text = Page + 1
            BtnPageFirst.IsEnabled = Page > 1
            BtnPageFirst.Opacity = If(Page > 1, 1, 0.2)
            BtnPageLeft.IsEnabled = Page > 0
            BtnPageLeft.Opacity = If(Page > 0, 1, 0.2)
            Dim IsRightEnabled As Boolean = '由于 WPF 的未知 bug，读取到的 IsEnabled 可能是错误的值（#3319）
                Storage.Results.Count > PAGE_SIZE * (Page + 1) OrElse
                Storage.CurseForgeOffset < Storage.CurseForgeTotal OrElse Storage.ModrinthOffset < Storage.ModrinthTotal
            BtnPageRight.IsEnabled = IsRightEnabled
            BtnPageRight.Opacity = If(IsRightEnabled, 1, 0.2)
            '错误信息
            If Storage.ErrorMessage Is Nothing Then
                HintError.Visibility = Visibility.Collapsed
            Else
                HintError.Visibility = Visibility.Visible
                HintError.Text = Storage.ErrorMessage
            End If
            '强制返回顶部
            ScrollToTop()
        Catch ex As Exception
            Logger.Error(ex, $"可视化{TypeNameSpaced}列表出错")
        End Try
    End Sub

    '自动重试
    Private Sub Load_State(sender As Object, state As MyLoading.MyLoadingState, oldState As MyLoading.MyLoadingState) Handles Load.StateChanged
        Select Case Loader.State
            Case LoadState.Failed
                Dim ErrorMessage As String = ""
                If Loader.Error IsNot Nothing Then ErrorMessage = Loader.Error.Message
                If ErrorMessage.Contains("不是有效的 json 文件") Then
                    Logger.Warn($"下载的{TypeNameSpaced}列表 json 文件损坏，已自动重试")
                    CType(Parent, MyPageRight).PageLoaderRestart()
                End If
        End Select
    End Sub

    '切换页码
    Private Sub BtnPageFirst_Click(sender As Object, e As RoutedEventArgs) Handles BtnPageFirst.Click
        ChangePage(0)
    End Sub
    Private Sub BtnPageLeft_Click(sender As Object, e As RoutedEventArgs) Handles BtnPageLeft.Click
        ChangePage(Page - 1)
    End Sub
    Private Sub BtnPageRight_Click(sender As Object, e As RoutedEventArgs) Handles BtnPageRight.Click
        ChangePage(Page + 1)
    End Sub
    Private Sub ChangePage(NewPage As Integer)
        CardPages.IsEnabled = False
        Page = NewPage
        FrmMain.BackToTop()
        Logger.Info($"{TypeName}：切换到第 {Page + 1} 页")
        RunInThread(
        Sub()
            Thread.Sleep(100) '等待向上滚的动画结束
            RunInUi(Sub() CardPages.IsEnabled = True)
            Loader.Start()
        End Sub)
    End Sub

#Region "搜索"

    '搜索按钮
    Private Sub StartNewSearch() Handles BtnSearchRun.Click
        If IsMcModSource() Then
            OpenMcModSearch()
            Return
        End If
        If IsModrinthMapSource() Then
            OpenModrinthMapSearch()
            Return
        End If
        Page = 0
        If Loader.ShouldStart(LoaderInput()) Then Storage = New ResourceSearcher.SearchResult '避免连续搜索两次导致 ProjectStorage 引用丢失（#1311）
        Loader.Start()
    End Sub
    Private Sub EnterTrigger(sender As Object, e As KeyEventArgs) Handles TextSearchName.KeyDown, TextSearchVersion.KeyDown
        If e.Key = Key.Enter Then StartNewSearch()
    End Sub

    'MC百科来源：资料站没有统一的文件下载接口，改为打开 MC百科搜索页
    Private Function IsMcModSource() As Boolean
        Dim Selected = TryCast(ComboSearchSource.SelectedItem, MyComboBoxItem)
        If Selected Is Nothing OrElse Selected.Tag Is Nothing Then Return False
        Return Val(Selected.Tag.ToString()) = 4
    End Function

    Private Function IsModrinthMapSource() As Boolean
        If PageType <> ResourceTypes.Map Then Return False
        Dim Selected = TryCast(ComboSearchSource.SelectedItem, MyComboBoxItem)
        If Selected Is Nothing OrElse Selected.Tag Is Nothing Then Return False
        Return Val(Selected.Tag.ToString()) = 2
    End Function

    Private Sub ComboSearchSource_SelectionChanged(sender As Object, e As System.Windows.Controls.SelectionChangedEventArgs) Handles ComboSearchSource.SelectionChanged
        UpdateSourceCards()
    End Sub

    Private Sub UpdateSourceCards()
        'XAML 加载期间 ComboSearchSource 的 IsSelected 会立即触发 SelectionChanged，
        '此时后续卡片/提示控件可能尚未实例化，需跳过，统一由 PageResource_Loaded 补刷。
        If ComboSearchSource Is Nothing OrElse CardMcMod Is Nothing OrElse CardModrinthMap Is Nothing OrElse
           CardProjects Is Nothing OrElse CardPages Is Nothing OrElse HintError Is Nothing OrElse
           HintModrinthMap Is Nothing Then Return
        Dim ShowMcMod As Boolean = IsMcModSource()
        Dim ShowModrinthMap As Boolean = IsModrinthMapSource()
        Dim HideResults As Boolean = ShowMcMod OrElse ShowModrinthMap
        CardMcMod.Visibility = If(ShowMcMod, Visibility.Visible, Visibility.Collapsed)
        CardModrinthMap.Visibility = If(ShowModrinthMap, Visibility.Visible, Visibility.Collapsed)
        CardProjects.Visibility = If(HideResults, Visibility.Collapsed, Visibility.Visible)
        CardPages.Visibility = If(HideResults, Visibility.Collapsed, Visibility.Visible)
        HintError.Visibility = If(HideResults OrElse Storage Is Nothing OrElse Storage.ErrorMessage Is Nothing, Visibility.Collapsed, Visibility.Visible)
        HintModrinthMap.Visibility = If(PageType = ResourceTypes.Map AndAlso Not HideResults, Visibility.Visible, Visibility.Collapsed)
    End Sub

    Private Sub BtnOpenModrinthMap_Click(sender As Object, e As RoutedEventArgs) Handles BtnOpenModrinthMap.Click
        OpenModrinthMapSearch()
    End Sub

    Private Sub OpenModrinthMapSearch()
        Dim Key As String = TextSearchName.Text.Trim()
        Dim Address As String = If(String.IsNullOrEmpty(Key), "https://modrinth.com/modpacks",
                                   "https://modrinth.com/modpacks?q=" & StringUtils.UrlEscape(Key))
        Try
            OpenWebsite(Address)
            Hint($"已打开 Modrinth 搜索：{If(String.IsNullOrEmpty(Key), "整合包/地图", Key)}", HintType.Blue)
        Catch ex As Exception
            Logger.Error(ex, "打开 Modrinth 搜索失败：" & Address)
            Hint("打开 Modrinth 搜索失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnOpenMcMod_Click(sender As Object, e As RoutedEventArgs) Handles BtnOpenMcMod.Click
        OpenMcModSearch()
    End Sub

    Private Sub OpenMcModSearch()
        Dim Key As String = TextSearchName.Text.Trim()
        Dim Address As String = If(String.IsNullOrEmpty(Key), "https://www.mcmod.cn/",
                                   "https://www.mcmod.cn/s?key=" & StringUtils.UrlEscape(Key) & "&site=all&filter=0")
        Try
            OpenWebsite(Address)
            Hint($"已打开 MC百科：{If(String.IsNullOrEmpty(Key), "首页", Key)}", HintType.Blue)
        Catch ex As Exception
            Logger.Error(ex, "打开 MC百科失败：" & Address)
            Hint("打开 MC百科失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    '重置按钮
    Private Sub ResetFilter() Handles BtnSearchReset.Click
        TextSearchName.Text = ""
        TextSearchVersion.Text = "全部 (也可自行输入)"
        TextSearchVersion.SelectedIndex = 0
        ComboSearchSource.SelectedIndex = 0
        ComboSearchTag.SelectedIndex = 0
        ComboSearchLoader.SelectedIndex = 0
        Loader.LastFinishedTime = 0 '要求强制重新开始
    End Sub

    '版本选择
    '#3067：当下拉菜单展开时，程序会被 WPF 挂起，因而无法更新 Grid 布局，所以必须延迟到下拉菜单收起后才能更新
    Private Sub TextSearchVersion_TextChanged() Handles TextSearchVersion.TextChanged
        If Not TextSearchVersion.IsDropDownOpen Then UpdateSearchLoaderVisibility()
    End Sub
    Private Sub UpdateSearchLoaderVisibility() Handles TextSearchVersion.DropDownClosed
        If PageType = ResourceTypes.Mod AndAlso (TextSearchVersion.Text.Contains(".") OrElse TextSearchVersion.Text.Contains("w")) Then
            ComboSearchLoader.Visibility = Visibility.Visible
            Grid.SetColumnSpan(TextSearchVersion, 1)
        Else
            ComboSearchLoader.Visibility = Visibility.Collapsed
            Grid.SetColumnSpan(TextSearchVersion, 2)
            ComboSearchLoader.SelectedIndex = 0
        End If
    End Sub

#End Region

    '安装已有整合包按钮
    Private Sub BtnSearchInstallModPack_Click(sender As Object, e As EventArgs) Handles BtnSearchInstallModPack.Click
        ModpackInstall()
    End Sub

End Class
