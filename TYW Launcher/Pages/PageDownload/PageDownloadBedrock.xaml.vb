Public Class PageDownloadBedrock

    Private IsLoad As Boolean = False

    Private Sub PageLoaded() Handles Me.Loaded
        If IsLoad Then Return
        IsLoad = True
        PanBack.ScrollToHome()
        RefreshList()
    End Sub

    ''' <summary>加载或刷新基岩版版本列表（后台拉取，UI 线程构建卡片）。</summary>
    Public Sub RefreshList(Optional Force As Boolean = False)
        If RestrictMcDownload Then
            PanBedrock.Children.Clear()
            Return
        End If
        '先显示加载提示，避免网络慢时页面看起来"没显示"
        RunInUi(Sub() ShowStatus("正在加载基岩版版本列表……", False))
        RunInNewThread(Sub()
                        Dim LastError As Exception = Nothing
                        For Attempt = 1 To 3
                            Try
                                ModBedrock.BedrockVersionListLoad(Force OrElse Attempt > 1)
                                RunInUi(AddressOf BedrockCardBuild)
                                Return
                            Catch ex As Exception
                                LastError = ex
                                Logger.Warn(ex, $"第 {Attempt} 次加载基岩版列表失败")
                                If Attempt < 3 Then Thread.Sleep(500 * Attempt)
                            End Try
                        Next
                        Dim Msg As String = If(LastError Is Nothing, "未知错误", LastError.Message)
                        RunInUi(Sub() ShowStatus("基岩版版本列表加载失败：" & Msg & vbCrLf & "点击此处重试", True))
                    End Sub, "Bedrock Install List")
    End Sub

    ''' <summary>显示加载中 / 失败重试提示，替代空白页面。</summary>
    Private Sub ShowStatus(Text As String, CanRetry As Boolean)
        PanBedrock.Children.Clear()
        If CanRetry Then
            Dim Btn As New MyButton With {
                .Text = Text,
                .Margin = New Thickness(0, 20, 0, 0),
                .Padding = New Thickness(14, 10, 14, 10),
                .HorizontalAlignment = HorizontalAlignment.Left,
                .ColorType = MyButton.ColorState.Highlight}
            AddHandler Btn.Click, Sub() RefreshList(True)
            PanBedrock.Children.Add(Btn)
        Else
            PanBedrock.Children.Add(New TextBlock With {
                .Text = Text,
                .Margin = New Thickness(4, 18, 0, 0),
                .FontSize = 14,
                .Foreground = ColorGray4,
                .TextWrapping = TextWrapping.Wrap})
        End If
    End Sub

    ''' <summary>构建基岩版栏目卡片（UI 线程）。</summary>
    Private Sub BedrockCardBuild()
        Try
            PanBedrock.Children.Clear()
            If ModBedrock.VersionList Is Nothing OrElse Not ModBedrock.VersionList.Any Then Return
            Dim BestArch As String = ModBedrock.BedrockBestArch()
            Dim Channels = {New KeyValuePair(Of String, Boolean)("基岩版 正式版", False),
                            New KeyValuePair(Of String, Boolean)("基岩版 预览版", True)}
            For Each Channel In Channels
                Dim List As List(Of BedrockVersionEntry) = ModBedrock.BedrockVersionFilter(Channel.Value)
                If Not List.Any Then Continue For
                '正式版用基岩方块图标，预览版用草径方块图标
                Dim IconFile As String = If(Channel.Value, "GrassPath.png", "Bedrock.png")
                Dim IconPath As String = PathImage & "Blocks/" & IconFile
                Dim Card As New MyCard With {.Title = Channel.Key, .Margin = New Thickness(0, 0, 0, 15)}
                Dim CardTitle As String = Channel.Key
                Dim CardCount As Integer = List.Count
                AddHandler Card.Loaded, Sub()
                                            Try
                                                CardTitleAddIcon(Card, CardTitle, IconPath, CardCount)
                                            Catch ex As Exception
                                                Logger.Warn(ex, "基岩版栏目图标加载失败")
                                            End Try
                                        End Sub
                Dim Stack As New StackPanel With {.Margin = New Thickness(20, MyCard.SwapedHeight, 18, 0), .VerticalAlignment = VerticalAlignment.Top, .RenderTransform = New TranslateTransform(0, 0)}
                Card.Children.Add(Stack)
                Card.SwapControl = Stack
                For Each Entry In List
                    Dim Item As New MyListItem With {
                        .Title = Entry.Version,
                        .Logo = IconPath,
                        .Type = MyListItem.CheckType.Clickable,
                        .Tag = Entry,
                        .MinPaddingRight = 50,
                        .Height = 38,
                        .IsScaleAnimationEnabled = False
                    }
                    Dim InfoParts As New List(Of String)
                    If Entry.ReleaseDate <> "" Then InfoParts.Add(Entry.ReleaseDate)
                    If Entry.BuildType = "GDK" Then InfoParts.Add(ModLang.T("GDK · 需正版"))
                    If Entry.Variations.ContainsKey(BestArch) Then InfoParts.Add(BestArch) Else InfoParts.Add(Entry.Variations.Keys.First())
                    Item.Info = String.Join("　", InfoParts)
                    AddHandler Item.Click, Sub(sender As Object, e As MouseEventArgs)
                                               Dim Clicked As BedrockVersionEntry = CType(CType(sender, MyListItem).Tag, BedrockVersionEntry)
                                               'GDK 版需要正版授权（Game Pass 或买断），没有正版装不上也玩不了，先提醒
                                               If Clicked.BuildType = "GDK" Then
                                                   If MyMsgBox(ModLang.T("GDK 版供 Xbox Game Pass 订阅用户或已购正版的用户使用：安装与启动都会校验微软许可证，没有正版授权将无法安装或进入游戏。") & vbCrLf & vbCrLf &
                                                               ModLang.T("没有正版的话，请选择同版本号的 UWP 正式版（不带 GDK 标记）。") & vbCrLf & vbCrLf &
                                                               ModLang.T("确定要下载 GDK 版吗？"),
                                                               ModLang.T("下载 GDK 版"), ModLang.T("继续下载"), ModLang.T("取消"), IsWarn:=True) <> 1 Then Return
                                               End If
                                               RunInNewThread(Sub()
                                                                  If ModBedrock.BedrockDownloadAndInstall(Clicked) Then
                                                                      '安装成功后刷新版本列表，新版本会像 Java 版一样出现在启动页
                                                                      McInstanceListForceRefresh = True
                                                                      LoaderFolderRun(McInstanceListLoader, McFolderSelected, LoaderFolderRunType.ForceRun, MaxDepth:=1, ExtraPath:="versions\", WaitForExit:=True)
                                                                      RunInUi(Sub() FrmLaunchLeft?.RefreshButtonsUI())
                                                                  End If
                                                              End Sub, "Bedrock Download")
                                           End Sub
                    Stack.Children.Add(Item)
                Next
                Card.IsSwapped = True
                PanBedrock.Children.Add(Card)
            Next
        Catch ex As Exception
            Logger.Error(ex, "构建基岩版版本列表失败")
        End Try
    End Sub

    ''' <summary>在卡片标题左侧加上方块图标（正式版为基岩、预览版为草径），并在标题后追加版本总数。</summary>
    Private Sub CardTitleAddIcon(Card As MyCard, Title As String, IconPath As String, Count As Integer)
        Dim TitleBlock As TextBlock = Card.MainTextBlock
        If TitleBlock Is Nothing Then Return
        Dim Icon As New MyImage With {
            .Source = IconPath,
            .Height = 17,
            .Margin = New Thickness(0, 0, 6, 0),
            .SnapsToDevicePixels = True}
        RenderOptions.SetBitmapScalingMode(Icon, BitmapScalingMode.Linear)
        TitleBlock.Inlines.Clear()
        TitleBlock.Inlines.Add(New InlineUIContainer(Icon) With {.BaselineAlignment = BaselineAlignment.Center})
        TitleBlock.Inlines.Add(New Run(Title))
        TitleBlock.Inlines.Add(New Run($"（{Count} 个版本）") With {.Foreground = ColorGray4, .FontSize = 12, .FontWeight = FontWeights.Normal})
    End Sub

End Class
