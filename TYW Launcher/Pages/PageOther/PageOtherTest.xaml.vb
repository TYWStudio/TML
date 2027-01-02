Public Class PageOtherTest

    ''' <summary>
    ''' 开始一个自定义下载任务（百宝箱/自定义事件使用）。
    ''' </summary>
    Public Shared Sub StartCustomDownload(Url As String, FileName As String, Optional Folder As String = Nothing)
        Try
            Dim CleanName As String = Path.GetFileName(Url.Split("?"c)(0).Split("#"c)(0))
            If String.IsNullOrEmpty(Folder) Then Folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) & "\Downloads\"
            If String.IsNullOrEmpty(FileName) OrElse FileName = "未知" Then FileName = CleanName
            If String.IsNullOrEmpty(FileName) Then FileName = "下载文件_" & Format(Now, "yyyyMMdd_HHmmss")
            Directory.CreateDirectory(Folder)
            Dim LocalPath As String = Folder & If(Folder.EndsWithF("\"), "", "\") & FileName
            Dim Task As New LoaderDownload(FileName, New List(Of NetFile) From {New NetFile({Url}, LocalPath)})
            Dim Combo As New LoaderCombo(Of Integer)("下载：" & FileName, {Task})
            Combo.Start()
            LoaderTaskbarAdd(Combo)
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
            Hint("已开始下载 " & FileName & "，保存于 " & Folder, HintType.Green)
        Catch ex As Exception
            Hint("下载失败：" & ex.Message, HintType.Red)
            Logger.Error(ex, "自定义下载失败")
        End Try
    End Sub

    ''' <summary>
    ''' 今日人品值（0-100）：按当天日期生成，同一天无论抽多少次都是同一个数字，跨天才会变化。
    ''' </summary>
    Public Shared Function JrrpValue() As Integer
        Dim SeedText As String = "TYW-Jrrp-" & Format(Date.Now, "yyyyMMdd")
        Dim Hash As Byte() = System.Security.Cryptography.MD5.Create().ComputeHash(System.Text.Encoding.UTF8.GetBytes(SeedText))
        Return CInt(CLng(BitConverter.ToUInt32(Hash, 0)) Mod 101)
    End Function

    ''' <summary>
    ''' 按人品值给出分档评语：每 10 点为一档（0-9、10-19 …… 90-99，100 单独一档）。
    ''' </summary>
    Public Shared Function JrrpComment(Value As Integer) As String
        Select Case Value
            Case 100
                Return "满人品！今天干什么都顺，记得把好运分一点给别人。"
            Case Is >= 90
                Return "欧气满满，钻石矿脉正在向你招手。"
            Case Is >= 80
                Return "运气极佳，适合挑战一直不敢打的地牢。"
            Case Is >= 70
                Return "手气挺好，赶紧去挖矿或者开箱吧。"
            Case Is >= 60
                Return "运气不错，适合出门探索新地形。"
            Case Is >= 50
                Return "普普通通的一天，稳扎稳打就好。"
            Case Is >= 40
                Return "差一点点就过半了，别灰心。"
            Case Is >= 30
                Return "今天有点平淡，做点简单的事吧。"
            Case Is >= 20
                Return "不太顺，先整理整理箱子、修修房子。"
            Case Is >= 10
                Return "运气有点背，下矿记得带水桶和床。"
            Case Else
                Return "今天连方块都不想放，早点休息吧。"
        End Select
    End Function

    Public Shared Sub Jrrp()
        Dim Value As Integer = JrrpValue()
        Hint($"今日人品为 {Value} 点！{JrrpComment(Value)}", If(Value < 50, HintType.Red, HintType.Green))
    End Sub

    Public Shared Sub RubbishClear()
        Try
            Dim Cleaned As Long = 0
            Dim Dirs As New List(Of String) From {PathTemp & "Cache", PathTemp & "Download"}
            For Each CleanDir In Dirs
                If Directory.Exists(CleanDir) Then
                    Try
                        Cleaned += New DirectoryInfo(CleanDir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(Function(f) f.Length)
                    Catch ignored As Exception
                    End Try
                    Directory.Delete(CleanDir, True)
                End If
            Next
            Hint("垃圾清理完成，共释放 " & Math.Round(Cleaned / 1024 / 1024, 1) & " MB", HintType.Green)
        Catch ex As Exception
            Hint("垃圾清理失败：" & ex.Message, HintType.Red)
            Logger.Error(ex, "垃圾清理失败")
        End Try
    End Sub

    '★ EmptyWorkingSet 的导出名在 psapi.dll 里；kernel32.dll 里是改名后的 K32EmptyWorkingSet。
    '  按原名去 kernel32 找会抛 EntryPointNotFoundException（早期版本就是这么写错的）。
    <Runtime.InteropServices.DllImport("psapi.dll", SetLastError:=True)>
    Private Shared Function EmptyWorkingSet(hProcess As IntPtr) As Boolean
    End Function

    '备用方案：kernel32 里的 SetProcessWorkingSetSize，最小/最大值都传 -1 时等同于清空工作集
    <Runtime.InteropServices.DllImport("kernel32.dll", SetLastError:=True)>
    Private Shared Function SetProcessWorkingSetSize(hProcess As IntPtr, minWorkingSet As IntPtr, maxWorkingSet As IntPtr) As Boolean
    End Function

    Public Shared Sub MemoryOptimize(ShowHint As Boolean)
        Try
            GC.Collect()
            GC.WaitForPendingFinalizers()
            GC.Collect()
            Using P = Process.GetCurrentProcess()
                Dim Ok As Boolean
                Try
                    Ok = EmptyWorkingSet(P.Handle)
                Catch ex As EntryPointNotFoundException
                    Ok = False
                End Try
                If Not Ok Then
                    'psapi 找不到该导出（极精简的运行环境）时退回 SetProcessWorkingSetSize，仍失败就静默跳过
                    Try
                        SetProcessWorkingSetSize(P.Handle, New IntPtr(-1), New IntPtr(-1))
                    Catch ex As Exception
                        Logger.Error(ex, "内存优化（备用方案）失败")
                    End Try
                End If
            End Using
            If ShowHint Then Hint("内存优化完成！", HintType.Green)
        Catch ex As Exception
            If ShowHint Then Hint("内存优化失败", HintType.Red)
            Logger.Error(ex, "内存优化失败")
        End Try
    End Sub

    Public Shared Sub MemoryOptimizeInternal(ShowHint As Boolean)
        MemoryOptimize(ShowHint)
    End Sub

    ''' <summary>
    ''' 对全系统中工作集大于 20MB 的进程逐个 EmptyWorkingSet，返回成功的个数。
    ''' 供提权进程（--deepmem 参数自启）调用，此时已具备管理员权限。
    ''' </summary>
    Public Shared Function DeepOptimizeAllProcesses() As Integer
        Dim Count As Integer = 0
        For Each P As Process In Process.GetProcesses()
            Try
                If P.WorkingSet64 < 20 * 1024 * 1024 Then Continue For
                Dim Ok As Boolean = False
                Try
                    Ok = EmptyWorkingSet(P.Handle)
                Catch ex As EntryPointNotFoundException
                    Ok = False
                End Try
                If Not Ok Then
                    Try
                        Ok = SetProcessWorkingSetSize(P.Handle, New IntPtr(-1), New IntPtr(-1))
                    Catch
                    End Try
                End If
                If Ok Then Count += 1
            Catch
            Finally
                Try
                    P.Dispose()
                Catch
                End Try
            End Try
        Next
        Return Count
    End Function

    ''' <summary>
    ''' 提权深度内存优化：先清理启动器自身，再以管理员权限自启一个启动器进程（--deepmem 参数，
    ''' UAC 弹窗显示为 TYW Launcher），由它对全系统高内存进程做深度整理。
    ''' 必须在非 UI 线程调用（内部会等待提权进程结束）。
    ''' </summary>
    Public Shared Sub DeepMemoryOptimize(ShowHint As Boolean)
        MemoryOptimize(False) '第一步：先清启动器自己（不需要提权）
        Dim ResultFile As String = PathTemp & "DeepMemResult.txt"
        Try
            If File.Exists(ResultFile) Then File.Delete(ResultFile)
        Catch
        End Try
        Try
            '以管理员权限自启启动器：UAC 弹窗显示 TYW Launcher 而不是 PowerShell
            Dim Psi As New ProcessStartInfo(PathExe) With {
                .Arguments = "--deepmem """ & ResultFile & """",
                .Verb = "runas",
                .WindowStyle = ProcessWindowStyle.Hidden,
                .UseShellExecute = True}
            Dim P = Process.Start(Psi)
            If P IsNot Nothing Then P.WaitForExit(120000)
            Dim CountValue As Integer = -1
            Try
                If File.Exists(ResultFile) Then Integer.TryParse(File.ReadAllText(ResultFile).Trim, CountValue)
            Catch
            End Try
            If Not ShowHint Then Return
            If CountValue > 0 Then
                Hint($"内存优化完成！已整理 {CountValue} 个进程的内存。", HintType.Green)
            ElseIf CountValue = 0 Then
                Hint("内存优化完成！", HintType.Green)
            Else
                '提权进程没能写回结果（例如被安全软件拦截）：不视为失败
                Hint("内存优化完成！", HintType.Green)
            End If
        Catch ex As Exception
            Dim W32 = TryCast(ex, System.ComponentModel.Win32Exception)
            If W32 IsNot Nothing AndAlso W32.NativeErrorCode = 1223 Then
                If ShowHint Then Hint("已取消管理员授权，仅清理了启动器自身的内存", HintType.Blue)
            Else
                If ShowHint Then Hint("深度内存优化失败：" & ex.Message, HintType.Red)
                Logger.Error(ex, "提权深度内存优化失败")
            End If
        End Try
    End Sub

    Public Shared Function GetRandomCave() As String
        Static Caves As New List(Of String) From {
            "与其最终离去，不如从未归来。",
            "在方寸屏幕之间，亦有山川湖海。",
            "每一个像素，都是世界的一块拼图。",
            "红石电路的尽头，是逻辑的浪漫。",
            "世界很大，区块未加载的地方更远。"
        }
        Return Caves(RandomInteger(0, Caves.Count - 1))
    End Function

    Public Shared Function GetRandomHint() As String
        Static Hints As New List(Of String) From {
            "按下 Ctrl + Tab 可以快速切换页面。",
            "在主页右键可以隐藏卡片。",
            "多版本共存时，记得为每个版本单独设置 Java。",
            "下载慢可以试试切换下载源（设置 → 系统 → 下载源）。",
            "游戏崩溃了？查看崩溃分析或许能直接找到原因。"
        }
        Return Hints(RandomInteger(0, Hints.Count - 1))
    End Function

    Public Shared Function GetRandomPresetHint() As String
        Static Presets As New List(Of String) From {
            "自定义主页可以用来展示服务器公告。",
            "背景音乐支持播放列表。",
            "版本隔离可以避免不同版本的 Mod 冲突。"
        }
        Return Presets(RandomInteger(0, Presets.Count - 1))
    End Function


    Private Sub BtnTestMemory_Click(sender As Object, e As EventArgs) Handles BtnTestMemory.Click
        Hint("正在请求管理员权限进行内存优化……")
        RunInNewThread(Sub() DeepMemoryOptimize(True), "Deep Memory Optimize")
    End Sub
    Private Sub BtnTestRubbish_Click(sender As Object, e As EventArgs) Handles BtnTestRubbish.Click
        If MyMsgBox("即将清理 TYW Launcher 的缓存目录（Cache / Download），清理后相关文件会自动重新下载。" & vbCrLf & "确定继续吗？", "垃圾清理", "确定", "取消") = 1 Then
            RubbishClear()
        End If
    End Sub
    Private Sub BtnTestJrrp_Click(sender As Object, e As EventArgs) Handles BtnTestJrrp.Click
        Dim Value As Integer = JrrpValue()
        '低于 50 时用警告样式（红色标题与按钮）提示
        MyMsgBox($"你今日的人品值为：{vbCrLf}{Value} 点{vbCrLf}{vbCrLf}{JrrpComment(Value)}", "今日人品", IsWarn:=Value < 50)
    End Sub
    Private Sub BtnTestHint_Click(sender As Object, e As EventArgs) Handles BtnTestHint.Click
        MyMsgBox(GetRandomHint(), "随机提示")
    End Sub
    Private Sub BtnTestCave_Click(sender As Object, e As EventArgs) Handles BtnTestCave.Click
        MyMsgBox(GetRandomCave(), "随机格言")
    End Sub
    Private Sub BtnTestDownload_Click(sender As Object, e As EventArgs) Handles BtnTestDownload.Click
        Dim Url As String = TextTestDownloadUrl.Text.Trim
        If String.IsNullOrEmpty(Url) Then
            MyMsgBox("请先输入下载地址。", "文件下载")
            Return
        End If
        StartCustomDownload(Url, TextTestDownloadName.Text.Trim)
    End Sub

    '---------- 工具清理 ----------

    Private Sub PageOtherTest_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        RefreshToolCleanInfo()
    End Sub

    Private Sub RefreshToolCleanInfo()
        If TextToolCleanInfo Is Nothing Then Return
        Try
            TextToolCleanInfo.Text = ModToolClean.ToolCleanSizeText()
        Catch ex As Exception
            TextToolCleanInfo.Text = "统计工具占用失败：" & ex.Message
            Logger.Warn(ex, "统计工具占用失败")
        End Try
    End Sub

    Private Sub ToolCleanCheck_Change(sender As Object, user As Boolean) Handles CheckToolCleanFrp.Change, CheckToolCleanP2P.Change, CheckToolCleanVoxLink.Change, CheckToolCleanTemp.Change
        If user Then RefreshToolCleanInfo()
    End Sub

    Private Sub BtnToolCleanRefresh_Click(sender As Object, e As EventArgs) Handles BtnToolCleanRefresh.Click
        RefreshToolCleanInfo()
        Hint(ModLang.T("工具占用统计已刷新"), Log:=False)
    End Sub

    Private Sub BtnToolCleanStart_Click(sender As Object, e As EventArgs) Handles BtnToolCleanStart.Click
        Dim Ids As New List(Of String)
        If CheckToolCleanFrp.Checked Then Ids.Add("frp")
        If CheckToolCleanP2P.Checked Then Ids.Add("p2p")
        If CheckToolCleanVoxLink.Checked Then Ids.Add("voxlink")
        If CheckToolCleanTemp.Checked Then Ids.Add("temp")
        If Ids.Count = 0 Then
            MyMsgBox(ModLang.T("请至少选择一类要清理的工具。"), ModLang.T("工具清理"))
            Return
        End If
        Dim Started As Boolean = ModToolClean.ToolCleanStart(Ids,
            Sub(Msg As String)
                Hint(Msg, HintType.Green)
                RefreshToolCleanInfo()
            End Sub)
        If Not Started Then Hint(ModLang.T("没有找到选中的可清理工具文件。"), HintType.Blue)
    End Sub

    Private Sub BtnToolCleanOpenDir_Click(sender As Object, e As EventArgs) Handles BtnToolCleanOpenDir.Click
        Try
            Dim Dir As String = Paths.AppDataThenName
            If Directory.Exists(Dir) Then
                Process.Start("explorer.exe", """" & Dir & """")
            Else
                Hint("工具目录还不存在", Log:=False)
            End If
        Catch ex As Exception
            Hint("打开工具目录失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    '---------- BT 种子下载 / ED2K 电驴下载 ----------

    Private Sub UpdateP2PUi(State As BtTaskState, Bar As ProgressBar, Lab As TextBlock, BtnStart As MyButton, BtnStop As MyButton)
        RunInUi(Sub()
                    If State Is Nothing Then
                        Bar.Value = 0
                        Lab.Text = "就绪"
                        BtnStart.IsEnabled = True
                        BtnStop.IsEnabled = False
                        Return
                    End If
                    Bar.Value = If(State.TotalLength > 0, State.Percent, 0)
                    Dim Text = State.StatusText
                    If State.TotalLength > 0 Then
                        Text &= "（" & Math.Round(State.CompletedLength / 1024.0 / 1024.0, 1) & " / " &
                                Math.Round(State.TotalLength / 1024.0 / 1024.0, 1) & " MB）"
                    End If
                    If Not String.IsNullOrWhiteSpace(State.Detail) Then Text &= " · " & State.Detail
                    Lab.Text = Text
                    Dim Active As Boolean = Not (State.Finished OrElse State.Failed OrElse State.Stopped)
                    BtnStart.IsEnabled = Not Active
                    BtnStop.IsEnabled = Active
                End Sub)
    End Sub

    ''' <summary>使用系统标准的大文件保存对话框选择目标文件，不再使用旧式小目录选择框。</summary>
    Private Function PickSaveFilePath(Title As String, CurrentText As String, DefaultDir As String) As String
        Dim InitialDir = DefaultDir
        Dim FileName As String = ""
        If Not String.IsNullOrWhiteSpace(CurrentText) Then
            Try
                Dim Dir = Path.GetDirectoryName(CurrentText.Trim)
                If Not String.IsNullOrWhiteSpace(Dir) AndAlso Directory.Exists(Dir) Then InitialDir = Dir
                FileName = Path.GetFileName(CurrentText.Trim)
            Catch
            End Try
        End If
        If String.IsNullOrWhiteSpace(FileName) Then FileName = "下载文件"
        Dim Dialog As New Microsoft.Win32.SaveFileDialog With {
            .Title = Title,
            .Filter = "所有文件 (*.*)|*.*",
            .AddExtension = False,
            .OverwritePrompt = False,
            .ValidateNames = True,
            .InitialDirectory = InitialDir,
            .FileName = FileName}
        If Dialog.ShowDialog() = True Then Return Dialog.FileName
        Return ""
    End Function

    Private Sub UpdateBtUi(State As BtTaskState)
        UpdateP2PUi(State, BarBt, TextBtStatus, BtnBtStart, BtnBtStop)
    End Sub

    Private Sub OnBtState(State As BtTaskState)
        UpdateBtUi(State)
    End Sub

    Private Sub BtnBtPickFile_Click(sender As Object, e As EventArgs) Handles BtnBtPickFile.Click
        Try
            Dim Dialog As New Microsoft.Win32.OpenFileDialog With {
                .Title = "选择 BT 种子文件",
                .Filter = "BT 种子文件 (*.torrent)|*.torrent|所有文件 (*.*)|*.*",
                .CheckFileExists = True,
                .Multiselect = False}
            If Dialog.ShowDialog() = True Then TextBtSource.Text = Dialog.FileName
        Catch ex As Exception
            Hint("选择种子文件失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnBtPickSaveFile_Click(sender As Object, e As EventArgs) Handles BtnBtPickSaveFile.Click
        Try
            Dim Picked = PickSaveFilePath("选择 BT 保存文件", TextBtSaveFile.Text, ModBtDownload.BtDefaultSaveDirectory(P2PEngine.Bt))
            If Not String.IsNullOrEmpty(Picked) Then TextBtSaveFile.Text = Picked
        Catch ex As Exception
            Hint("选择保存文件失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnBtStart_Click(sender As Object, e As EventArgs) Handles BtnBtStart.Click
        Dim Source As String = TextBtSource.Text.Trim
        If String.IsNullOrWhiteSpace(Source) Then
            MyMsgBox("请先选择 .torrent 种子文件，或输入磁力链接 / .torrent 下载地址。", "BT 种子下载")
            Return
        End If
        Try
            Dim Started As Boolean = ModBtDownload.BtStartDownload(Source, TextBtSaveFile.Text.Trim, AddressOf OnBtState)
            If Not Started Then Hint("已有 P2P 任务正在下载，请先停止当前任务。", HintType.Blue)
        Catch ex As ArgumentException
            MyMsgBox(ex.Message, "BT 种子下载")
        Catch ex As Exception
            Logger.Error(ex, "启动 BT 下载失败")
        End Try
    End Sub

    Private Sub BtnBtStop_Click(sender As Object, e As EventArgs) Handles BtnBtStop.Click
        ModBtDownload.BtStopDownload()
    End Sub

    Private Sub BtnBtOpenFolder_Click(sender As Object, e As EventArgs) Handles BtnBtOpenFolder.Click
        Try
            Dim Target = If(String.IsNullOrWhiteSpace(TextBtSaveFile.Text), "", Path.GetDirectoryName(TextBtSaveFile.Text.Trim))
            If String.IsNullOrWhiteSpace(Target) Then Target = ModBtDownload.BtDefaultSaveDirectory(P2PEngine.Bt)
            Directory.CreateDirectory(Target)
            Process.Start("explorer.exe", Target)
        Catch ex As Exception
            Hint("打开目录失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub TextBtSource_PreviewDrop(sender As Object, e As DragEventArgs)
        If e.Data IsNot Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then
            Dim Files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
            If Files IsNot Nothing AndAlso Files.Length > 0 Then
                TextBtSource.Text = Files(0)
                e.Handled = True
            End If
        End If
    End Sub

    '---------- ED2K 电驴下载 ----------

    Private Sub UpdateEd2kUi(State As BtTaskState)
        UpdateP2PUi(State, BarEd2k, TextEd2kStatus, BtnEd2kStart, BtnEd2kStop)
    End Sub

    Private Sub OnEd2kState(State As BtTaskState)
        UpdateEd2kUi(State)
    End Sub

    Private Sub BtnEd2kPickSaveFile_Click(sender As Object, e As EventArgs) Handles BtnEd2kPickSaveFile.Click
        Try
            Dim HintName = ""
            Dim Link = TextEd2kLink.Text.Trim()
            If Link.StartsWith("ed2k://", StringComparison.OrdinalIgnoreCase) Then
                Dim Parts = Link.Split("|"c)
                If Parts.Length >= 3 Then HintName = Parts(2)
            End If
            Dim Current = TextEd2kSaveFile.Text
            If String.IsNullOrWhiteSpace(Current) AndAlso Not String.IsNullOrWhiteSpace(HintName) Then
                Current = Path.Combine(ModBtDownload.BtDefaultSaveDirectory(P2PEngine.Ed2k), HintName)
            End If
            Dim Picked = PickSaveFilePath("选择 ED2K 保存文件", Current, ModBtDownload.BtDefaultSaveDirectory(P2PEngine.Ed2k))
            If Not String.IsNullOrEmpty(Picked) Then TextEd2kSaveFile.Text = Picked
        Catch ex As Exception
            Hint("选择保存文件失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnEd2kStart_Click(sender As Object, e As EventArgs) Handles BtnEd2kStart.Click
        Dim Link As String = TextEd2kLink.Text.Trim
        If String.IsNullOrWhiteSpace(Link) Then
            MyMsgBox("请先输入 ed2k://|file|…… 格式的电驴链接。", "ED2K 下载")
            Return
        End If
        Try
            Dim Started As Boolean = ModBtDownload.Ed2kStartDownload(Link, TextEd2kSaveFile.Text.Trim, AddressOf OnEd2kState)
            If Not Started Then Hint("已有 P2P 任务正在下载，请先停止当前任务。", HintType.Blue)
        Catch ex As ArgumentException
            MyMsgBox(ex.Message, "ED2K 下载")
        Catch ex As Exception
            Logger.Error(ex, "启动 ED2K 下载失败")
        End Try
    End Sub

    Private Sub BtnEd2kStop_Click(sender As Object, e As EventArgs) Handles BtnEd2kStop.Click
        ModBtDownload.BtStopDownload()
    End Sub

    Private Sub BtnEd2kOpenFolder_Click(sender As Object, e As EventArgs) Handles BtnEd2kOpenFolder.Click
        Try
            Dim Target = If(String.IsNullOrWhiteSpace(TextEd2kSaveFile.Text), "", Path.GetDirectoryName(TextEd2kSaveFile.Text.Trim))
            If String.IsNullOrWhiteSpace(Target) Then Target = ModBtDownload.BtDefaultSaveDirectory(P2PEngine.Ed2k)
            Directory.CreateDirectory(Target)
            Process.Start("explorer.exe", Target)
        Catch ex As Exception
            Hint("打开目录失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub TextEd2kLink_PreviewDrop(sender As Object, e As DragEventArgs)
        If e.Data IsNot Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then
            Dim Files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
            If Files IsNot Nothing AndAlso Files.Length > 0 Then
                Dim First = Files(0)
                If First.StartsWith("ed2k://", StringComparison.OrdinalIgnoreCase) Then
                    TextEd2kLink.Text = First
                ElseIf File.Exists(First) Then
                    Try
                        Dim Content = File.ReadAllText(First, Encoding.UTF8)
                        Dim Match = System.Text.RegularExpressions.Regex.Match(Content, "ed2k://\|file\|[^\r\n|]+\|\d+\|[0-9a-fA-F]{32}\|/", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                        If Match.Success Then TextEd2kLink.Text = Match.Value
                    Catch
                    End Try
                End If
                e.Handled = True
            End If
        End If
    End Sub

End Class
