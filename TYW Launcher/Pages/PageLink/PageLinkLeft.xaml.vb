Public Class PageLinkLeft
    Implements IRefreshable

    Public PageID As FormMain.PageSubType = FormMain.PageSubType.LinkMain

    Private Sub PageCheck(sender As FrameworkElement, e As RouteEventArgs) Handles ItemLinkRoom.Check, ItemServerList.Check
        If sender.Tag IsNot Nothing Then PageChange(Val(sender.Tag))
    End Sub

    Public Function PageGet(Optional ID As FormMain.PageSubType = -1)
        If ID = -1 Then ID = PageID
        Select Case ID
            Case FormMain.PageSubType.LinkMain
                If FrmLinkMain Is Nothing Then FrmLinkMain = New PageLinkMain
                Return FrmLinkMain
            Case FormMain.PageSubType.LinkServerList
                If FrmServerList Is Nothing Then FrmServerList = New PageServerList
                Return FrmServerList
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

    Public Sub Refresh_Click(sender As Object, e As EventArgs)
        Refresh(Val(sender.Tag))
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        Refresh(FrmMain.PageCurrentSub)
    End Sub

    Public Sub Refresh(SubType As FormMain.PageSubType)
        Select Case SubType
            Case FormMain.PageSubType.LinkServerList
                FrmServerList?.ReloadList()
                ItemServerList.Checked = True
            Case Else
                ItemLinkRoom.Checked = True
        End Select
    End Sub

End Class
