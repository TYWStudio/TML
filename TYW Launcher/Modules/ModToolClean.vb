Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Text

''' <summary>百宝箱「工具清理」中的一类可清理工具。</summary>
Public Class ToolCleanCategory
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public Property Description As String = ""
    Public Property Files As New List(Of String)
    Public Property ProcessNames As New List(Of String)

    Public ReadOnly Property Size As Long
        Get
            Dim Total As Long = 0
            For Each FilePath In Files
                Try
                    Total += New FileInfo(FilePath).Length
                Catch
                End Try
            Next
            Return Total
        End Get
    End Property
End Class

''' <summary>扫描并清理启动器按需下载的外置工具（FRP / BT / VoxLink / 临时缓存），清理过程显示为右下角任务。</summary>
Public Module ModToolClean

    Private ReadOnly Property ToolRoot As String
        Get
            Return Paths.AppDataThenName
        End Get
    End Property

    Private Shared Function CollectFiles(RelativeDir As String, ParamArray Patterns As String()) As List(Of String)
        Dim Result As New List(Of String)
        Dim Dir As String = Path.Combine(ToolRoot, RelativeDir)
        If Not Directory.Exists(Dir) Then Return Result
        Try
            For Each Pattern In Patterns
                For Each Found In Directory.EnumerateFiles(Dir, Pattern, SearchOption.AllDirectories)
                    If Not Result.Any(Function(x) String.Equals(x, Found, StringComparison.OrdinalIgnoreCase)) Then Result.Add(Found)
                Next
            Next
        Catch ex As Exception
            Logger.Warn(ex, "扫描工具清理目录失败：" & Dir)
        End Try
        Return Result
    End Function

    ''' <summary>扫描所有可清理的工具类别（只列外置工具文件，不动配置、拓展与游戏数据）。</summary>
    Public Function ToolCleanCategories() As List(Of ToolCleanCategory)
        Dim List As New List(Of ToolCleanCategory)

        List.Add(New ToolCleanCategory With {
            .Id = "frp",
            .Name = "FRP 客户端",
            .Description = "各服务商自动下载的 frpc 程序（保留隧道配置）",
            .Files = CollectFiles("FRP", "frpc_*.exe", "frpc.exe"),
            .ProcessNames = New List(Of String) From {"frpc"}
        })

        List.Add(New ToolCleanCategory With {
            .Id = "p2p",
            .Name = "BT / ED2K 内核",
            .Description = "百宝箱文件下载使用的 aria2c / aria2-next 程序（保留目录清单）",
            .Files = CollectFiles("BT", "aria2c_*.exe", "aria2next_*.exe", "aria2c.exe", "aria2next.exe"),
            .ProcessNames = New List(Of String) From {"aria2c", "aria2next"}
        })

        List.Add(New ToolCleanCategory With {
            .Id = "voxlink",
            .Name = "VoxLink 内核",
            .Description = "联机大厅自动下载的 VoxLink CLI / UI 程序",
            .Files = CollectFiles("VoxLink", "VoxLink-*.exe"),
            .ProcessNames = New List(Of String) From {"VoxLink-CLI-windows-amd64", "VoxLink-UI-windows-amd64"}
        })

        List.Add(New ToolCleanCategory With {
            .Id = "temp",
            .Name = "临时下载残留",
            .Description = "FRP / BT / VoxLink 目录下未完成的下载与临时安装包",
            .Files = CollectFiles("FRP", "*.downloading", "*.zip", "*.tmp", "*.part", "*.tmlext").
                     Concat(CollectFiles("BT", "*.downloading", "*.zip", "*.tmp", "*.part")).
                     Concat(CollectFiles("VoxLink", "*.downloading", "*.zip", "*.tmp", "*.part")).
                     Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        })

        Return List
    End Function

    Public Function ToolCleanSizeText(Optional Categories As List(Of ToolCleanCategory) = Nothing) As String
        If Categories Is Nothing Then Categories = ToolCleanCategories()
        Dim Total = Categories.Sum(Function(c) c.Size)
        Dim Count = Categories.Sum(Function(c) c.Files.Count)
        If Total >= 1024L * 1024 * 1024 Then
            Return "可清理 " & Count & " 个文件，共 " & Math.Round(Total / 1024.0 / 1024 / 1024, 2) & " GB"
        Else
            Return "可清理 " & Count & " 个文件，共 " & Math.Round(Total / 1024.0 / 1024, 1) & " MB"
        End If
    End Function

    ''' <summary>判断某个工具文件是否正在被执行（避免删除运行中的 exe 失败）。</summary>
    Private Shared Function ToolCleanIsRunning(FilePath As String, ProcessNames As IEnumerable(Of String)) As Boolean
        For Each Name In ProcessNames
            Dim Processes As Process() = Nothing
            Try
                Processes = Process.GetProcessesByName(Name)
            Catch
                Continue For
            End Try
            For Each P In Processes
                Try
                    Dim ExePath = P.MainModule.FileName
                    If String.Equals(ExePath.Replace("/", "\").ToLowerInvariant(), FilePath.Replace("/", "\").ToLowerInvariant(), StringComparison.Ordinal) Then
                        Return True
                    End If
                Catch
                End Try
            Next
        Next
        Return False
    End Function

    ''' <summary>
    ''' 启动工具清理任务，任务会出现在启动器右下角的任务列表中。
    ''' OnDone 在 UI 线程回调，参数为结果摘要。
    ''' </summary>
    Public Function ToolCleanStart(Ids As IEnumerable(Of String), Optional OnDone As Action(Of String) = Nothing) As Boolean
        If Ids Is Nothing Then Return False
        Dim IdSet As New HashSet(Of String)(Ids, StringComparer.OrdinalIgnoreCase)
        Dim Categories = ToolCleanCategories().Where(Function(c) IdSet.Contains(c.Id)).ToList()
        Dim Targets As New List(Of String)
        Dim ProcessNames As New List(Of String)
        For Each Cat In Categories
            For Each F In Cat.Files
                If Not Targets.Any(Function(x) String.Equals(x, F, StringComparison.OrdinalIgnoreCase)) Then Targets.Add(F)
            Next
            For Each PN In Cat.ProcessNames
                If Not ProcessNames.Any(Function(x) String.Equals(x, PN, StringComparison.OrdinalIgnoreCase)) Then ProcessNames.Add(PN)
            Next
        Next
        If Targets.Count = 0 Then Return False

        Dim DeletedCount As Integer = 0
        Dim FreedBytes As Long = 0
        Dim SkippedRunning As New List(Of String)
        Dim FailedList As New List(Of String)

        Dim Worker As New RedoableWorker(
            Sub(c, p)
                Dim Done As Integer = 0
                For Each PathItem In Targets
                    If c.HasValue Then c.Value.ThrowIfCancellationRequested()
                    Try
                        If Not File.Exists(PathItem) Then Continue For
                        If ProcessNames.Count > 0 AndAlso ToolCleanIsRunning(PathItem, ProcessNames) Then
                            SkippedRunning.Add(IO.Path.GetFileName(PathItem))
                            Continue For
                        End If
                        Dim Len As Long = New FileInfo(PathItem).Length
                        File.Delete(PathItem)
                        DeletedCount += 1
                        FreedBytes += Len
                    Catch ex As Exception
                        FailedList.Add(IO.Path.GetFileName(PathItem) & "（" & ex.Message & "）")
                        Logger.Warn(ex, "清理工具文件失败：" & PathItem)
                    End Try
                    Done += 1
                    If p IsNot Nothing Then p.Set(CDbl(Done) / Targets.Count)
                Next
                Dim Msg As String = ModLang.T("工具清理完成，已删除 {Count} 个文件，释放 {Size} MB").
                                    Replace("{Count}", DeletedCount).
                                    Replace("{Size}", Math.Round(FreedBytes / 1024.0 / 1024, 1).ToString())
                If SkippedRunning.Count > 0 Then Msg &= vbCrLf & ModLang.T("跳过正在运行的：") & String.Join("、", SkippedRunning.Distinct())
                If FailedList.Count > 0 Then Msg &= vbCrLf & ModLang.T("清理失败：") & String.Join("、", FailedList.Take(5))
                Logger.Info(Msg.Replace(vbCrLf, "；"))
                If OnDone IsNot Nothing Then RunInUi(Sub() OnDone(Msg))
            End Sub)

        Dim TaskName As String = "清理工具（" & String.Join("、", Categories.Select(Function(c) c.Name)) & "）"
        Dim Combo As New LoaderCombo(Of String)(TaskName, {
            New LoaderWorker("删除选中工具文件", Worker) With {.ProgressWeight = 1}
        })
        Combo.Start()
        LoaderTaskbarAdd(Combo)
        If FrmMain IsNot Nothing Then
            FrmMain.BtnExtraDownload.ShowRefresh()
            FrmMain.BtnExtraDownload.Ribble()
        End If
        Return True
    End Function

End Module
