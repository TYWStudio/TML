Public Class PageLinkLeft
    Implements IRefreshable

    Public PageID As FormMain.PageSubType = FormMain.PageSubType.LinkMain

    Private Sub PageCheck(sender As FrameworkElement, e As RouteEventArgs) Handles ItemLinkRoom.Check,
        ItemFrpCustom.Check, ItemFrpChml.Check, ItemFrpOpen.Check, ItemFrpSakura.Check, ItemFrpNatApp.Check
        If sender.Tag IsNot Nothing Then PageChange(Val(sender.Tag))
    End Sub

    Public Function PageGet(Optional ID As FormMain.PageSubType = -1)
        If ID = -1 Then ID = PageID
        Select Case ID
            Case FormMain.PageSubType.LinkMain
                If FrmLinkMain Is Nothing Then FrmLinkMain = New PageLinkMain
                Return FrmLinkMain
            Case FormMain.PageSubType.LinkFrpCustom
                If FrmFrpCustom Is Nothing Then FrmFrpCustom = New PageFrpCustom
                Return FrmFrpCustom
            Case FormMain.PageSubType.LinkFrpChml
                If FrmFrpChml Is Nothing Then FrmFrpChml = New PageFrpChml
                Return FrmFrpChml
            Case FormMain.PageSubType.LinkFrpOpen
                If FrmFrpOpen Is Nothing Then FrmFrpOpen = New PageFrpOpen
                Return FrmFrpOpen
            Case FormMain.PageSubType.LinkFrpSakura
                If FrmFrpSakura Is Nothing Then FrmFrpSakura = New PageFrpSakura
                Return FrmFrpSakura
            Case FormMain.PageSubType.LinkFrpNatApp
                If FrmFrpNatApp Is Nothing Then FrmFrpNatApp = New PageFrpNatApp
                Return FrmFrpNatApp
            Case Else
                Throw New Exception("未知的联机子页面种类：" & ID)
        End Select
    End Function

    Public Sub PageChange(ID As FormMain.PageSubType)
        If PageID = ID Then Return
        AniControlEnabled += 1
        Try
            PageChangeRun(PageGet(ID))
            PageID = ID
        Catch ex As Exception
            Logger.Error(ex, $"切换联机分页面失败（ID {ID}）")
        Finally
            AniControlEnabled -= 1
        End Try
    End Sub

    Private Shared Sub PageChangeRun(Target As MyPageRight)
        AniStop("FrmMain PageChangeRight")
        If Target.Parent IsNot Nothing Then Target.SetValue(ContentPresenter.ContentProperty, Nothing)
        FrmMain.PageRight = Target
        CType(FrmMain.PanMainRight.Child, MyPageRight).PageOnExit()
        AniStart({
            AaCode(Sub()
                       CType(FrmMain.PanMainRight.Child, MyPageRight).PageOnForceExit()
                       FrmMain.PanMainRight.Child = FrmMain.PageRight
                       FrmMain.PageRight.Opacity = 0
                   End Sub, 130),
            AaCode(Sub()
                       FrmMain.PageRight.Opacity = 1
                       FrmMain.PageRight.PageOnEnter()
                   End Sub, 30, True)
        }, "PageLeft PageChange")
    End Sub

    ''' <summary>NatApp 只在闭源拓展加载后出现。</summary>
    Public Sub UpdateLinkExtensions()
        If ItemFrpNatApp Is Nothing Then Return
        Dim Loaded = ModExt.IsLinkExtensionLoaded("com.tyw.frp.natapp")
        If Loaded Then
            ItemFrpNatApp.Visibility = Visibility.Visible
        Else
            If PageID = FormMain.PageSubType.LinkFrpNatApp Then PageChange(FormMain.PageSubType.LinkMain)
            ItemFrpNatApp.Visibility = Visibility.Collapsed
        End If
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        UpdateLinkExtensions()
        Select Case PageID
            Case FormMain.PageSubType.LinkFrpCustom
                FrmFrpCustom?.Refresh()
                ItemFrpCustom.Checked = True
            Case FormMain.PageSubType.LinkFrpChml
                FrmFrpChml?.Refresh()
                ItemFrpChml.Checked = True
            Case FormMain.PageSubType.LinkFrpOpen
                FrmFrpOpen?.Refresh()
                ItemFrpOpen.Checked = True
            Case FormMain.PageSubType.LinkFrpSakura
                FrmFrpSakura?.Refresh()
                ItemFrpSakura.Checked = True
            Case FormMain.PageSubType.LinkFrpNatApp
                FrmFrpNatApp?.Refresh()
                ItemFrpNatApp.Checked = True
            Case Else
                ItemLinkRoom.Checked = True
        End Select
    End Sub

End Class
