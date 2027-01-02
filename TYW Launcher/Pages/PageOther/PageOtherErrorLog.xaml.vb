Public Class PageOtherErrorLog

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        RefreshLogs()
    End Sub

    ''' <summary>从本地错误日志归档重新加载列表。</summary>
    Public Sub RefreshLogs()
        If PanLogs Is Nothing Then Return
        PanLogs.Children.Clear()
        Dim Entries As List(Of ErrorLogEntry) = ModSecret.GetErrorHistory()
        If Entries.Count = 0 Then
            LabSummary.Text = "暂无错误日志记录。出现错误并自动上报后，完整编号与详情会显示在这里。"
            BtnCopyLatest.IsEnabled = False
            BtnClear.IsEnabled = False
            Return
        End If
        LabSummary.Text = "共 " & Entries.Count & " 条错误日志，按时间倒序排列。点击任意编号即可复制完整编号。"
        BtnCopyLatest.IsEnabled = True
        BtnClear.IsEnabled = True
        For Each Entry As ErrorLogEntry In Entries
            PanLogs.Children.Add(BuildLogCard(Entry))
        Next
    End Sub

    ''' <summary>构建单条错误日志卡片。</summary>
    Private Function BuildLogCard(Entry As ErrorLogEntry) As MyCard
        Dim Card As New MyCard With {
            .Margin = New Thickness(0, 0, 0, 12),
            .Title = If(String.IsNullOrEmpty(Entry.Id), "待补报编号 · " & Entry.TimeText, "错误编号：" & Entry.Id)}
        Dim Box As New StackPanel With {.Margin = New Thickness(22, 42, 20, 16)}

        Dim LabMeta As New TextBlock With {
            .Text = "时间：" & Entry.TimeText & "　　" & Entry.VersionText,
            .FontSize = 11,
            .Opacity = 0.6,
            .TextWrapping = TextWrapping.Wrap,
            .Margin = New Thickness(0, 0, 0, 6)}
        Box.Children.Add(LabMeta)

        Dim LabTitle As New TextBlock With {
            .Text = Entry.Title,
            .FontSize = 13,
            .FontWeight = FontWeights.Bold,
            .TextWrapping = TextWrapping.Wrap,
            .Margin = New Thickness(0, 0, 0, 8)}
        Box.Children.Add(LabTitle)

        Dim LabId As New TextBlock With {
            .Text = If(String.IsNullOrEmpty(Entry.Id), "错误编号：等待联网补报后自动生成", "错误编号：" & Entry.Id),
            .FontSize = 13,
            .TextWrapping = TextWrapping.Wrap,
            .Foreground = TryCast(FindResource("ColorBrushRedDark"), Brush),
            .Cursor = Cursors.Hand,
            .ToolTip = "点击复制完整错误编号",
            .Margin = New Thickness(0, 0, 0, 8)}
        Dim CapturedId As String = Entry.Id
        AddHandler LabId.MouseLeftButtonUp,
            Sub(sender As Object, e As MouseButtonEventArgs)
                CopyErrorId(CapturedId)
            End Sub
        Box.Children.Add(LabId)

        Dim LabDetail As New TextBlock With {
            .Text = Entry.Content,
            .FontSize = 11,
            .Opacity = 0.75,
            .TextWrapping = TextWrapping.Wrap,
            .Visibility = Visibility.Collapsed,
            .Margin = New Thickness(0, 6, 0, 10)}

        Dim BtnRow As New StackPanel With {.Orientation = Orientation.Horizontal, .Margin = New Thickness(0, 2, 0, 0)}
        Dim BtnCopyId As New MyButton With {
            .Text = "复制错误编号",
            .MinWidth = 130,
            .Height = 32,
            .Padding = New Thickness(13, 0, 13, 0),
            .Margin = New Thickness(0, 0, 10, 0),
            .ColorType = MyButton.ColorState.Highlight}
        AddHandler BtnCopyId.Click,
            Sub(sender As Object, e As EventArgs)
                CopyErrorId(CapturedId)
            End Sub
        BtnRow.Children.Add(BtnCopyId)

        Dim BtnCopyAll As New MyButton With {
            .Text = "复制完整日志",
            .MinWidth = 130,
            .Height = 32,
            .Padding = New Thickness(13, 0, 13, 0),
            .Margin = New Thickness(0, 0, 10, 0)}
        AddHandler BtnCopyAll.Click,
            Sub(sender As Object, e As EventArgs)
                ClipboardSet(Entry.Content, False)
                Hint("已复制完整错误日志！", HintType.Green)
            End Sub
        BtnRow.Children.Add(BtnCopyAll)

        Dim BtnToggle As New MyButton With {
            .Text = "展开详情",
            .MinWidth = 100,
            .Height = 32,
            .Padding = New Thickness(13, 0, 13, 0),
            .Margin = New Thickness(0, 0, 10, 0)}
        AddHandler BtnToggle.Click,
            Sub(sender As Object, e As EventArgs)
                If LabDetail.Visibility = Visibility.Visible Then
                    LabDetail.Visibility = Visibility.Collapsed
                    BtnToggle.Text = "展开详情"
                Else
                    LabDetail.Visibility = Visibility.Visible
                    BtnToggle.Text = "收起详情"
                End If
            End Sub
        BtnRow.Children.Add(BtnToggle)
        Box.Children.Add(BtnRow)
        Box.Children.Add(LabDetail)
        Card.Children.Add(Box)
        Return Card
    End Function

    ''' <summary>复制完整错误编号（不截断、不省略）。</summary>
    Friend Shared Sub CopyErrorId(LogId As String)
        If String.IsNullOrWhiteSpace(LogId) Then
            Hint("该条记录尚未取得服务端错误编号，请联网后点击「刷新」。", HintType.Blue)
            Return
        End If
        ClipboardSet(LogId, False)
        Hint("已复制错误编号：" & LogId, HintType.Green)
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As EventArgs) Handles BtnRefresh.Click
        RefreshLogs()
        Hint("错误日志已刷新", Log:=False)
    End Sub

    Private Sub BtnCopyLatest_Click(sender As Object, e As EventArgs) Handles BtnCopyLatest.Click
        Dim Entries As List(Of ErrorLogEntry) = ModSecret.GetErrorHistory()
        Dim LatestId As String = ""
        For Each Entry As ErrorLogEntry In Entries
            If Not String.IsNullOrWhiteSpace(Entry.Id) Then
                LatestId = Entry.Id
                Exit For
            End If
        Next
        CopyErrorId(LatestId)
    End Sub

    Private Sub BtnOpenFolder_Click(sender As Object, e As EventArgs) Handles BtnOpenFolder.Click
        Try
            Dim Target As String = ModSecret.ErrorHistoryFolder
            Directory.CreateDirectory(Target)
            Process.Start("explorer.exe", Target)
        Catch ex As Exception
            Hint("打开错误日志目录失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnClear_Click(sender As Object, e As EventArgs) Handles BtnClear.Click
        If MyMsgBox("确定要清空本机保存的所有错误日志记录吗？" & vbCrLf & "已上报到服务端的记录不会受影响。", "清空错误日志", "清空", "取消") <> 1 Then Return
        Try
            Dim Target As String = ModSecret.ErrorHistoryFolder
            If Directory.Exists(Target) Then
                For Each F As String In Directory.GetFiles(Target, "error-*.log")
                    Try
                        File.Delete(F)
                    Catch
                    End Try
                Next
            End If
            RefreshLogs()
            Hint("错误日志已清空", HintType.Green)
        Catch ex As Exception
            Hint("清空错误日志失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

End Class
