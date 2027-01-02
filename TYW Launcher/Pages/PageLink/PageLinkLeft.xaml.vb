Public Class PageLinkLeft
    Implements IRefreshable

    Public PageID As FormMain.PageSubType = FormMain.PageSubType.LinkMain

    Private Sub PageCheck(sender As FrameworkElement, e As RouteEventArgs) Handles ItemLinkRoom.Check, ItemFrp.Check
        If sender.Tag IsNot Nothing Then PageChange(Val(sender.Tag))
    End Sub

    Public Function PageGet(Optional ID As FormMain.PageSubType = -1)
        If ID = -1 Then ID = PageID
        Select Case ID
            Case FormMain.PageSubType.LinkMain
                If FrmLinkMain Is Nothing Then FrmLinkMain = New PageLinkMain
                Return FrmLinkMain
            Case FormMain.PageSubType.LinkFrp
                If FrmLinkFrp Is Nothing Then FrmLinkFrp = New PageLinkFrp
                Return FrmLinkFrp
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

    Public Sub Refresh() Implements IRefreshable.Refresh
        If PageID = FormMain.PageSubType.LinkFrp Then
            FrmLinkFrp?.Refresh()
            ItemFrp.Checked = True
        Else
            ItemLinkRoom.Checked = True
        End If
    End Sub

End Class
