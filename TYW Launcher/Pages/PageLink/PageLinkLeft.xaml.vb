Public Class PageLinkLeft
    Implements IRefreshable

    Public PageID As FormMain.PageSubType = FormMain.PageSubType.LinkMain

    Private Sub PageCheck(sender As FrameworkElement, e As RouteEventArgs) Handles ItemLinkRoom.Check,
        ItemFrp.Check, ItemVoxLink.Check
        If sender.Tag IsNot Nothing Then PageChange(Val(sender.Tag))
    End Sub

    Public Function PageGet(Optional ID As FormMain.PageSubType = -1)
        If ID = -1 Then ID = PageID
        Select Case ID
            Case FormMain.PageSubType.LinkMain
                If FrmLinkMain Is Nothing Then FrmLinkMain = New PageLinkMain
                Return FrmLinkMain
            Case FormMain.PageSubType.LinkFrpHub
                If FrmFrpHub Is Nothing Then FrmFrpHub = New PageFrpHub
                Return FrmFrpHub
            Case FormMain.PageSubType.LinkVoxLink
                If FrmLinkVoxLink Is Nothing Then FrmLinkVoxLink = New PageLinkVoxLink
                Return FrmLinkVoxLink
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
                If FrmFrpHub Is Nothing Then FrmFrpHub = New PageFrpHub
                FrmFrpHub.ShowSub(4)
                Return FrmFrpHub
            Case FormMain.PageSubType.LinkFrpMeFrp
                If FrmFrpHub Is Nothing Then FrmFrpHub = New PageFrpHub
                FrmFrpHub.ShowSub(5)
                Return FrmFrpHub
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

    ''' <summary>NatApp 拓展只在 FRP 集合页内显示。</summary>
    Public Sub UpdateLinkExtensions()
        FrmFrpHub?.UpdateExtensions()
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        UpdateLinkExtensions()
        Select Case PageID
            Case FormMain.PageSubType.LinkFrpHub
                FrmFrpHub?.Refresh()
                ItemFrp.Checked = True
            Case FormMain.PageSubType.LinkVoxLink
                FrmLinkVoxLink?.Refresh()
                ItemVoxLink.Checked = True
            Case FormMain.PageSubType.LinkFrpCustom, FormMain.PageSubType.LinkFrpChml,
                 FormMain.PageSubType.LinkFrpOpen, FormMain.PageSubType.LinkFrpSakura,
                 FormMain.PageSubType.LinkFrpNatApp, FormMain.PageSubType.LinkFrpMeFrp
                Dim SubId = CInt(PageID) - CInt(FormMain.PageSubType.LinkFrpCustom)
                If FrmFrpHub Is Nothing Then FrmFrpHub = New PageFrpHub
                FrmFrpHub.ShowSub(SubId)
                If PageID <> FormMain.PageSubType.LinkFrpHub Then PageChange(FormMain.PageSubType.LinkFrpHub)
                FrmFrpHub.Refresh()
                ItemFrp.Checked = True
            Case Else
                ItemLinkRoom.Checked = True
        End Select
    End Sub

End Class
