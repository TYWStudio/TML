Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq
Imports System.Net.Sockets

''' <summary>一条常用 Minecraft 服务器记录。</summary>
Public Class ServerEntry
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public Property Address As String = ""
    Public Property Version As String = ""
    Public Property Description As String = ""
End Class

''' <summary>服务器列表持久化数据结构。</summary>
Public Class ServerListStore
    Public Property Version As Integer = 1
    Public Property AutoJoinId As String = ""
    Public Property Servers As New List(Of ServerEntry)
End Class

''' <summary>全局服务器列表存储与地址校验。</summary>
Public Module ModServerList

    Private ReadOnly Property StorePath As String
        Get
            Return Paths.AppDataThenName & "ServerList.json"
        End Get
    End Property

    Public Function ServerListLoad() As ServerListStore
        Try
            If Not FileUtils.Exists(StorePath) Then Return New ServerListStore()
            Dim Json = FileUtils.ReadAsString(StorePath)
            If String.IsNullOrWhiteSpace(Json) Then Return New ServerListStore()
            Dim Data = JsonConvert.DeserializeObject(Of ServerListStore)(Json)
            If Data Is Nothing Then Return New ServerListStore()
            If Data.Servers Is Nothing Then Data.Servers = New List(Of ServerEntry)()
            For Each Item In Data.Servers
                If String.IsNullOrEmpty(Item.Id) Then Item.Id = Guid.NewGuid().ToString("N")
                If Item.Address Is Nothing Then Item.Address = ""
                If Item.Name Is Nothing Then Item.Name = ""
            Next
            Return Data
        Catch ex As Exception
            Logger.Warn(ex, "读取服务器列表失败")
            Return New ServerListStore()
        End Try
    End Function

    Public Sub ServerListSave(Data As ServerListStore)
        If Data Is Nothing Then Return
        DirectoryUtils.Create(Paths.AppDataThenName)
        FileUtils.Write(StorePath, JsonConvert.SerializeObject(Data, Formatting.Indented))
    End Sub

    ''' <summary>获取被设为「默认自动加入」的服务器地址；若未设置或已删除则返回空串。</summary>
    Public Function ServerAutoJoinAddress() As String
        Dim Data = ServerListLoad()
        If String.IsNullOrEmpty(Data.AutoJoinId) Then Return ""
        Dim Target = Data.Servers.FirstOrDefault(Function(s) s.Id = Data.AutoJoinId)
        If Target Is Nothing Then Return ""
        Return Target.Address
    End Function

    ''' <summary>校验并规范化服务器地址，返回 Nothing 表示合法；否则返回错误说明。</summary>
    Public Function ServerCheckAddress(Address As String, ByRef Normalized As String) As String
        Normalized = If(Address, "").Trim()
        If Normalized = "" Then Return "请填写服务器地址！"
        '去掉常见协议头与结尾斜杠
        If Normalized.StartsWithF("http://") Then Normalized = Normalized.Substring(7)
        If Normalized.StartsWithF("https://") Then Normalized = Normalized.Substring(8)
        If Normalized.StartsWithF("mc://") Then Normalized = Normalized.Substring(5)
        Normalized = Normalized.TrimEnd("/"c)
        For Each Ch In Normalized
            If Char.IsWhiteSpace(Ch) OrElse Ch = """"c OrElse Ch = "'"c OrElse Ch = "\"c Then
                Return "服务器地址不能包含空格、引号或反斜杠！"
            End If
        Next
        Dim Host As String = Normalized
        Dim Port As Integer = 25565
        If Normalized.Contains(":") Then
            Dim Parts = Normalized.Split(":"c)
            If Parts.Length <> 2 Then Return "地址格式应为 服务器IP:端口，例如 mc.example.com:25565！"
            Host = Parts(0).Trim
            If Not Integer.TryParse(Parts(1).Trim, Port) OrElse Port < 1 OrElse Port > 65535 Then
                Return "端口号应为 1 ~ 65535 之间的数字！"
            End If
        End If
        If Host = "" Then Return "请填写服务器 IP 或域名！"
        Return Nothing
    End Function

    ''' <summary>尝试 TCP 连接服务器以检测可达性，返回耗时毫秒；不可达返回 -1。</summary>
    Public Function ServerTryConnect(Address As String, Optional TimeoutMs As Integer = 2500) As Integer
        Dim Host As String = Address
        Dim Port As Integer = 25565
        If Address.Contains(":") Then
            Dim Parts = Address.Split(":"c)
            Host = Parts(0)
            Integer.TryParse(Parts(1), Port)
        End If
        Dim Watch = Diagnostics.Stopwatch.StartNew()
        Try
            Using Client As New TcpClient()
                Dim Task = Client.ConnectAsync(Host, Port)
                If Not Task.Wait(TimeoutMs) Then Return -1
                Watch.Stop()
                Return CInt(Watch.ElapsedMilliseconds)
            End Using
        Catch ex As Exception
            Return -1
        End Try
    End Function

End Module
