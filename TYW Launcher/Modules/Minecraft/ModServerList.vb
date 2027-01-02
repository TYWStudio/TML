Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq
Imports System.IO.Compression
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text

''' <summary>一条常用 Minecraft 服务器记录，名称与地址与游戏目录的 servers.dat 同步。</summary>
Public Class ServerEntry
    Public Property Id As String = ""
    Public Property Name As String = ""
    Public Property Address As String = ""
    Public Property Version As String = ""
    Public Property Description As String = ""
    Public Property Icon As String = ""
    Public Property AcceptTextures As Boolean = False
End Class

''' <summary>服务器列表的启动器扩展元数据（默认自动加入、版本与备注），按一个 Minecraft 工作目录存一份。</summary>
Public Class ServerListStore
    Public Property Version As Integer = 1
    Public Property AutoJoinId As String = ""
    Public Property Servers As New List(Of ServerEntry)
End Class

''' <summary>ServerList.json 的顶层结构：按 Minecraft 工作目录（与版本隔离一一对应）分开保存扩展元数据。</summary>
Public Class ServerListMetaFile
    Public Property Version As Integer = 1
    Public Property Entries As New Dictionary(Of String, ServerListStore)(StringComparer.OrdinalIgnoreCase)
End Class

''' <summary>
''' 服务器列表管理。列表本体直接读写 Minecraft 的 servers.dat：
''' 未开启版本隔离时使用 .minecraft\servers.dat，开启版本隔离时使用该版本隔离目录内的 servers.dat；
''' 启动器的扩展字段（默认自动加入、版本、备注）按同一个工作目录分开保存在 ServerList.json 中，
''' 避免不同版本、不同版本隔离状态之间串台。
''' </summary>
Public Module ModServerList

    Private ReadOnly Property MetaPath As String
        Get
            Return Paths.AppDataThenName & "ServerList.json"
        End Get
    End Property

    ''' <summary>当前版本实际使用的 Minecraft 工作目录（已包含版本隔离判定），以 \ 结尾。</summary>
    Private Function ServerListRootPath(Optional Instance As McInstance = Nothing) As String
        Dim Target = If(Instance, McInstanceSelected)
        If Target Is Nothing Then Return PathUtils.AddSlashSuffix(McFolderSelected)
        Dim Unused = Target.PathIndie '触发版本隔离自动判定，未隔离时返回 McFolderSelected
        Return PathUtils.AddSlashSuffix(Target.PathIndie)
    End Function

    ''' <summary>扩展元数据的分组键：同一个游戏工作目录共用一份，版本隔离后各版本互不干扰。</summary>
    Private Function MetaKey(Optional Instance As McInstance = Nothing) As String
        Return ServerListRootPath(Instance).TrimEnd("\"c, "/"c).ToLowerInvariant()
    End Function

    ''' <summary>当前版本对应的服务器列表文件路径：Java 为 servers.dat，基岩版为 server_list.json。</summary>
    Public Function ServerListDatPath(Optional Instance As McInstance = Nothing) As String
        Dim Target = If(Instance, McInstanceSelected)
        If Target IsNot Nothing AndAlso Target.IsBedrock Then Return BedrockServerListPath(Target)
        Return ServerListRootPath(Instance) & "servers.dat"
    End Function

    ''' <summary>
    ''' 基岩版服务器列表路径：UWP 在 com.mojang\server_list.json；
    ''' GDK 按玩家档案存在 %APPDATA%\Minecraft Bedrock[ Preview]\Users\&lt;玩家ID&gt;\server_list.json。
    ''' </summary>
    Public Function BedrockServerListPath(Instance As McInstance) As String
        If Instance Is Nothing Then Return ModBedrock.BedrockMojangFolder(False, "UWP") & "server_list.json"
        Dim Preview As Boolean = Instance.BedrockChannel = "preview"
        Dim BuildType As String = If(Instance.BedrockBuildType, "UWP")
        '如果版本目录里放了隔离数据，优先用版本自己的 server_list.json
        Dim Isolated As String = PathUtils.AddSlashSuffix(Instance.PathVersion) & "Minecraft Bedrock\server_list.json"
        If BuildType = "GDK" Then
            Dim Base As String = PathUtils.AddSlashSuffix(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) &
                                 If(Preview, "Minecraft Bedrock Preview", "Minecraft Bedrock") & "\Users\"
            If DirectoryUtils.Exists(Base) Then
                Dim Account = ModBedrockAuth.GetCachedAccount()
                If Account IsNot Nothing AndAlso Not String.IsNullOrEmpty(Account.Xuid) Then
                    Dim PlayerPath As String = Base & Account.Xuid & "\server_list.json"
                    If FileUtils.Exists(PlayerPath) Then Return PlayerPath
                End If
                For Each SubDir In Directory.GetDirectories(Base)
                    Dim PlayerPath As String = PathUtils.AddSlashSuffix(SubDir) & "server_list.json"
                    If FileUtils.Exists(PlayerPath) Then Return PlayerPath
                Next
                Return Base & "Shared\server_list.json"
            End If
        End If
        Return ModBedrock.BedrockMojangFolder(Preview, BuildType) & "server_list.json"
    End Function

    ''' <summary>由名称与地址生成稳定的条目 ID，用于关联 servers.dat 与扩展元数据。</summary>
    Public Function ServerId(Name As String, Address As String) As String
        Using Hasher = MD5.Create()
            Dim Hash = Hasher.ComputeHash(Encoding.UTF8.GetBytes(If(Name, "") & ChrW(0) & If(Address, "")))
            Return BitConverter.ToString(Hash).Replace("-", "").ToLowerInvariant()
        End Using
    End Function

    Private Function MetaNormalize(Data As ServerListStore) As ServerListStore
        If Data Is Nothing Then Return New ServerListStore()
        If Data.Servers Is Nothing Then Data.Servers = New List(Of ServerEntry)()
        Dim OldAutoJoin = Data.AutoJoinId
        For Each Item In Data.Servers
            If Item.Address Is Nothing Then Item.Address = ""
            If Item.Name Is Nothing Then Item.Name = ""
            Dim NewId = ServerId(Item.Name, Item.Address)
            If OldAutoJoin = Item.Id Then Data.AutoJoinId = NewId '从旧的随机 ID 迁移到确定性 ID
            Item.Id = NewId
        Next
        Return Data
    End Function

    Private Function MetaLoadAll() As ServerListMetaFile
        Dim Empty As New ServerListMetaFile()
        Try
            If Not FileUtils.Exists(MetaPath) Then Return Empty
            Dim Json = FileUtils.ReadAsString(MetaPath)
            If String.IsNullOrWhiteSpace(Json) Then Return Empty
            Dim Obj = Newtonsoft.Json.Linq.JObject.Parse(Json)
            If Obj("Entries") IsNot Nothing AndAlso Obj("Entries").Type = Newtonsoft.Json.Linq.JTokenType.Object Then
                Dim Data = JsonConvert.DeserializeObject(Of ServerListMetaFile)(Json)
                If Data Is Nothing OrElse Data.Entries Is Nothing Then Return Empty
                For Each Key In Data.Entries.Keys.ToList()
                    Data.Entries(Key) = MetaNormalize(Data.Entries(Key))
                Next
                Return Data
            End If
            '兼容旧版单份 ServerList.json：迁移到未版本隔离的 .minecraft 根目录分组
            Dim Legacy = JsonConvert.DeserializeObject(Of ServerListStore)(Json)
            If Legacy IsNot Nothing Then
                Dim RootKey = PathUtils.AddSlashSuffix(McFolderSelected).TrimEnd("\"c, "/"c).ToLowerInvariant()
                Empty.Entries(RootKey) = MetaNormalize(Legacy)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取服务器列表扩展信息失败")
        End Try
        Return Empty
    End Function

    ''' <summary>读取指定 Minecraft 工作目录的扩展元数据。</summary>
    Private Function MetaLoad(Optional Instance As McInstance = Nothing) As ServerListStore
        Dim All = MetaLoadAll()
        Dim Key = MetaKey(Instance)
        If All.Entries.ContainsKey(Key) Then Return All.Entries(Key)
        Return New ServerListStore()
    End Function

    Private Sub MetaSave(Data As ServerListStore, Optional Instance As McInstance = Nothing)
        If Data Is Nothing Then Return
        Try
            Dim All = MetaLoadAll()
            All.Entries(MetaKey(Instance)) = MetaNormalize(Data)
            DirectoryUtils.Create(Paths.AppDataThenName)
            FileUtils.Write(MetaPath, JsonConvert.SerializeObject(All, Formatting.Indented))
        Catch ex As Exception
            Logger.Warn(ex, "保存服务器列表扩展信息失败")
        End Try
    End Sub

    ''' <summary>读取指定版本对应目录的 servers.dat，并合并该目录自己的启动器扩展元数据。</summary>
    Public Function ServerListLoad(Optional Instance As McInstance = Nothing) As ServerListStore
        Dim Target = If(Instance, McInstanceSelected)
        If Target IsNot Nothing AndAlso Target.IsBedrock Then Return BedrockServerListLoad(Target)
        Dim Meta = MetaLoad(Instance)
        Dim DatPath = ServerListDatPath(Instance)
        Dim Result As New ServerListStore With {.Version = Meta.Version, .AutoJoinId = Meta.AutoJoinId}
        If IO.File.Exists(DatPath) Then
            Try
                Dim Entries = ServerDatRead(IO.File.ReadAllBytes(DatPath))
                For Each E In Entries
                    E.Id = ServerId(E.Name, E.Address)
                    Dim Extra = Meta.Servers.FirstOrDefault(Function(m) m.Id = E.Id)
                    If Extra IsNot Nothing Then
                        E.Version = Extra.Version
                        E.Description = Extra.Description
                    End If
                Next
                Result.Servers = Entries
            Catch ex As Exception
                Logger.Warn(ex, "解析 servers.dat 失败：" & DatPath)
                Result.Servers = New List(Of ServerEntry)()
            End Try
        End If
        '只以当前目录的 servers.dat 为准，绝不回退到全局或其他版本的列表，否则版本隔离会串台
        Return Result
    End Function

    ''' <summary>把服务器列表写回指定版本对应目录的 servers.dat，并保存该目录自己的扩展元数据。</summary>
    Public Sub ServerListSave(Data As ServerListStore, Optional Instance As McInstance = Nothing)
        If Data Is Nothing Then Return
        Dim Target = If(Instance, McInstanceSelected)
        If Target IsNot Nothing AndAlso Target.IsBedrock Then
            BedrockServerListSave(Data, Target)
            Return
        End If
        For Each Item In Data.Servers
            If String.IsNullOrEmpty(Item.Id) Then Item.Id = ServerId(Item.Name, Item.Address)
        Next
        Try
            Dim DatPath = ServerListDatPath(Instance)
            DirectoryUtils.Create(IO.Path.GetDirectoryName(DatPath))
            Dim Bytes = ServerDatWrite(Data.Servers)
            Dim Temp = DatPath & ".tmplist"
            Try
                IO.File.WriteAllBytes(Temp, Bytes)
                IO.File.Copy(Temp, DatPath, True)
            Finally
                Try
                    If IO.File.Exists(Temp) Then IO.File.Delete(Temp)
                Catch
                End Try
            End Try
        Catch ex As Exception
            Logger.Error(ex, "写入 servers.dat 失败")
        End Try
        MetaSave(Data, Instance)
    End Sub

    ''' <summary>读取基岩版 server_list.json，并与该版本对应的扩展元数据合并。</summary>
    Public Function BedrockServerListLoad(Instance As McInstance) As ServerListStore
        Dim Meta = MetaLoad(Instance)
        Dim Result As New ServerListStore With {.Version = Meta.Version, .AutoJoinId = Meta.AutoJoinId}
        Dim ListPath As String = BedrockServerListPath(Instance)
        If FileUtils.Exists(ListPath) Then
            Try
                Dim Arr = JArray.Parse(FileUtils.ReadAsString(ListPath))
                For Each Token In Arr
                    Dim Obj = TryCast(Token, JObject)
                    If Obj Is Nothing Then Continue For
                    Dim Host As String = If(Obj("address")?.ToString(), "").Trim()
                    If Host = "" Then Continue For
                    Dim Port As Integer = Val(If(Obj("port")?.ToString(), "19132"))
                    If Port <= 0 Then Port = 19132
                    '兼容旧格式：address 直接写成 host:port
                    If Host.Contains(":"c) Then
                        Dim Parts = Host.Split(":"c)
                        Host = Parts(0)
                        If Parts.Length > 1 AndAlso Val(Parts(1)) > 0 Then Port = CInt(Val(Parts(1)))
                    End If
                    Dim Entry As New ServerEntry With {
                        .Name = If(Obj("name")?.ToString(), Host),
                        .Address = Host & ":" & Port,
                        .Version = "基岩版"}
                    Entry.Id = ServerId(Entry.Name, Entry.Address)
                    Dim Extra = Meta.Servers.FirstOrDefault(Function(m) m.Id = Entry.Id)
                    If Extra IsNot Nothing Then
                        Entry.Version = Extra.Version
                        Entry.Description = Extra.Description
                    End If
                    Result.Servers.Add(Entry)
                Next
            Catch ex As Exception
                Logger.Warn(ex, "解析基岩版 server_list.json 失败：" & ListPath)
            End Try
        End If
        Return Result
    End Function

    ''' <summary>把服务器列表写回基岩版 server_list.json 并保存扩展元数据。</summary>
    Public Sub BedrockServerListSave(Data As ServerListStore, Instance As McInstance)
        If Data Is Nothing OrElse Instance Is Nothing Then Return
        For Each Item In Data.Servers
            If String.IsNullOrEmpty(Item.Id) Then Item.Id = ServerId(Item.Name, Item.Address)
        Next
        Try
            Dim ListPath As String = BedrockServerListPath(Instance)
            DirectoryUtils.Create(IO.Path.GetDirectoryName(ListPath))
            Dim Arr As New JArray()
            For Each Item In Data.Servers
                Dim Host As String = If(Item.Address, "").Trim()
                Dim Port As Integer = 19132
                If Host.Contains(":"c) Then
                    Dim Parts = Host.Split(":"c)
                    Host = Parts(0)
                    If Parts.Length > 1 AndAlso Val(Parts(1)) > 0 Then Port = CInt(Val(Parts(1)))
                End If
                Arr.Add(New JObject From {
                    {"name", If(Item.Name, Host)},
                    {"address", Host},
                    {"port", Port}})
            Next
            Dim Temp = ListPath & ".tmplist"
            Try
                IO.File.WriteAllText(Temp, Arr.ToString(Newtonsoft.Json.Formatting.Indented), New UTF8Encoding(False))
                IO.File.Copy(Temp, ListPath, True)
            Finally
                Try
                    If IO.File.Exists(Temp) Then IO.File.Delete(Temp)
                Catch
                End Try
            End Try
        Catch ex As Exception
            Logger.Error(ex, "写入基岩版 server_list.json 失败")
        End Try
        MetaSave(Data, Instance)
    End Sub

    ''' <summary>获取被设为「默认自动加入」的服务器地址；若未设置或已删除则返回空串。</summary>
    Public Function ServerAutoJoinAddress(Optional Instance As McInstance = Nothing) As String
        Dim Data = ServerListLoad(Instance)
        If String.IsNullOrEmpty(Data.AutoJoinId) Then Return ""
        Dim Target = Data.Servers.FirstOrDefault(Function(s) s.Id = Data.AutoJoinId)
        If Target Is Nothing Then Return ""
        Return Target.Address
    End Function

    ''' <summary>校验并规范化服务器地址，返回 Nothing 表示合法；否则返回错误说明。</summary>
    Public Function ServerCheckAddress(Address As String, ByRef Normalized As String, Optional DefaultPort As Integer = 25565) As String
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
        If Not Normalized.Contains(":") Then Normalized = Host & ":" & DefaultPort
        Return Nothing
    End Function

    ''' <summary>用 RakNet UDP Unconnected Ping 检测基岩版服务器延迟；不可达返回 -1。</summary>
    Public Function BedrockServerTryConnect(Address As String, Optional TimeoutMs As Integer = 2500) As Integer
        Dim Host As String = Address
        Dim Port As Integer = 19132
        If Address.Contains(":"c) Then
            Dim Parts = Address.Split(":"c)
            Host = Parts(0)
            If Parts.Length > 1 Then Integer.TryParse(Parts(1), Port)
        End If
        Dim Watch = Diagnostics.Stopwatch.StartNew()
        Try
            Using Client As New System.Net.Sockets.UdpClient()
                Client.Client.ReceiveTimeout = TimeoutMs
                Dim Packet As New List(Of Byte) From {&H1}
                Dim TimeBytes = BitConverter.GetBytes(Watch.ElapsedMilliseconds)
                Packet.AddRange(TimeBytes)
                Packet.AddRange({&H0, &HFF, &HFF, &H0, &HFE, &HFE, &HFE, &HFE, &HFD, &HFD, &HFD, &HFD, &H12, &H34, &H56, &H78})
                Packet.AddRange(BitConverter.GetBytes(123456789L))
                Dim Data = Packet.ToArray()
                Client.Send(Data, Data.Length, Host, Port)
                Dim Remote As New System.Net.IPEndPoint(System.Net.IPAddress.Any, 0)
                Client.Receive(Remote)
                Watch.Stop()
                Return CInt(Watch.ElapsedMilliseconds)
            End Using
        Catch ex As Exception
            Return -1
        End Try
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

#Region "servers.dat（GZip + NBT）读写"

    Private Function ServerDatRead(Bytes As Byte()) As List(Of ServerEntry)
        Dim Raw As Byte() = Bytes
        If Bytes.Length >= 2 AndAlso Bytes(0) = &H1F AndAlso Bytes(1) = &H8B Then
            Using MS As New IO.MemoryStream(Bytes), GZ As New GZipStream(MS, CompressionMode.Decompress), Out As New IO.MemoryStream()
                GZ.CopyTo(Out)
                Raw = Out.ToArray()
            End Using
        End If
        Dim Root = New NbtReader(Raw).ReadRoot()
        Dim Result As New List(Of ServerEntry)()
        If Not Root.ContainsKey("servers") Then Return Result
        Dim List = TryCast(Root("servers"), List(Of Object))
        If List Is Nothing Then Return Result
        For Each Obj In List
            Dim Map = TryCast(Obj, Dictionary(Of String, Object))
            If Map Is Nothing Then Continue For
            Dim Name = If(TryCast(If(Map.ContainsKey("name"), Map("name"), Nothing), String), "")
            Dim Address = If(TryCast(If(Map.ContainsKey("ip"), Map("ip"), Nothing), String), "")
            If String.IsNullOrWhiteSpace(Name) AndAlso String.IsNullOrWhiteSpace(Address) Then Continue For
            Dim Icon = If(TryCast(If(Map.ContainsKey("icon"), Map("icon"), Nothing), String), "")
            Dim Accept As Boolean = False
            If Map.ContainsKey("acceptTextures") AndAlso TypeOf Map("acceptTextures") Is Byte Then
                Accept = CByte(Map("acceptTextures")) <> 0
            End If
            Result.Add(New ServerEntry With {.Name = Name, .Address = Address, .Icon = Icon, .AcceptTextures = Accept})
        Next
        Return Result
    End Function

    Private Function ServerDatWrite(Servers As IEnumerable(Of ServerEntry)) As Byte()
        Dim Items = Servers.ToList()
        Using Out As New IO.MemoryStream(), W As New IO.BinaryWriter(Out, Encoding.UTF8)
            W.Write(CByte(10)) : WriteNbtString(W, "")
            W.Write(CByte(9)) : WriteNbtString(W, "servers") : W.Write(CByte(10))
            WriteNbtInt(W, Items.Count)
            For Each Item In Items
                W.Write(CByte(8)) : WriteNbtString(W, "name") : WriteNbtString(W, Item.Name)
                W.Write(CByte(8)) : WriteNbtString(W, "ip") : WriteNbtString(W, Item.Address)
                If Not String.IsNullOrEmpty(Item.Icon) Then
                    W.Write(CByte(8)) : WriteNbtString(W, "icon") : WriteNbtString(W, Item.Icon)
                End If
                If Item.AcceptTextures Then
                    W.Write(CByte(1)) : WriteNbtString(W, "acceptTextures") : W.Write(CByte(1))
                End If
                W.Write(CByte(0))
            Next
            W.Write(CByte(0))
            W.Flush()
            Dim Raw = Out.ToArray()
            Using Compressed As New IO.MemoryStream()
                Using GZ As New GZipStream(Compressed, CompressionMode.Compress, True)
                    GZ.Write(Raw, 0, Raw.Length)
                End Using
                Return Compressed.ToArray()
            End Using
        End Using
    End Function

    Private Sub WriteNbtInt(W As IO.BinaryWriter, Value As Integer)
        W.Write(CByte((Value >> 24) And &HFF))
        W.Write(CByte((Value >> 16) And &HFF))
        W.Write(CByte((Value >> 8) And &HFF))
        W.Write(CByte(Value And &HFF))
    End Sub

    Private Sub WriteNbtString(W As IO.BinaryWriter, Value As String)
        Dim B = Encoding.UTF8.GetBytes(If(Value, ""))
        W.Write(CByte((B.Length >> 8) And &HFF))
        W.Write(CByte(B.Length And &HFF))
        W.Write(B)
    End Sub

    Private Class NbtReader
        Private ReadOnly Data As Byte()
        Private Pos As Integer = 0

        Public Sub New(Bytes As Byte())
            Data = Bytes
        End Sub

        Public Function ReadByte() As Byte
            If Pos >= Data.Length Then Throw New EndOfStreamException()
            Dim B = Data(Pos)
            Pos += 1
            Return B
        End Function

        Public Function ReadShort() As Short
            If Pos + 2 > Data.Length Then Throw New EndOfStreamException()
            Dim B = ReadBytes(2)
            If BitConverter.IsLittleEndian Then Array.Reverse(B)
            Return BitConverter.ToInt16(B, 0)
        End Function

        Public Function ReadInt() As Integer
            Dim B = ReadBytes(4)
            If BitConverter.IsLittleEndian Then Array.Reverse(B)
            Return BitConverter.ToInt32(B, 0)
        End Function

        Public Function ReadLong() As Long
            Dim B = ReadBytes(8)
            If BitConverter.IsLittleEndian Then Array.Reverse(B)
            Return BitConverter.ToInt64(B, 0)
        End Function

        Public Function ReadString() As String
            Dim Len = ReadShort()
            If Len < 0 Then Throw New InvalidDataException("NBT 字符串长度为负")
            Return Encoding.UTF8.GetString(ReadBytes(Len))
        End Function

        Public Function ReadRoot() As Dictionary(Of String, Object)
            If ReadByte() <> 10 Then Throw New InvalidDataException("servers.dat 不是有效的 NBT 复合标签")
            Dim Unused = ReadString()
            Return ReadCompound()
        End Function

        Public Function ReadCompound() As Dictionary(Of String, Object)
            Dim Map As New Dictionary(Of String, Object)(StringComparer.Ordinal)
            Do
                Dim TagType = ReadByte()
                If TagType = 0 Then Return Map
                Dim Name = ReadString()
                Map(Name) = ReadPayload(TagType)
            Loop
        End Function

        Public Function ReadPayload(TagType As Byte) As Object
            Select Case TagType
                Case 1
                    Return ReadByte()
                Case 2
                    Return ReadShort()
                Case 3
                    Return ReadInt()
                Case 4
                    Return ReadLong()
                Case 5
                    Dim B = ReadBytes(4)
                    If BitConverter.IsLittleEndian Then Array.Reverse(B)
                    Return BitConverter.ToSingle(B, 0)
                Case 6
                    Dim B = ReadBytes(8)
                    If BitConverter.IsLittleEndian Then Array.Reverse(B)
                    Return BitConverter.ToDouble(B, 0)
                Case 7
                    Return ReadBytes(ReadInt())
                Case 8
                    Return ReadString()
                Case 9
                    Dim ElemType = ReadByte()
                    Dim Count = ReadInt()
                    Dim List As New List(Of Object)()
                    For i = 1 To Count
                        List.Add(ReadPayload(ElemType))
                    Next
                    Return List
                Case 10
                    Return ReadCompound()
                Case 11
                    Dim Count = ReadInt()
                    If Count = 0 Then Return New Integer() {}
                    Dim Arr(Count - 1) As Integer
                    For i = 0 To Count - 1
                        Arr(i) = ReadInt()
                    Next
                    Return Arr
                Case 12
                    Dim Count = ReadInt()
                    If Count = 0 Then Return New Long() {}
                    Dim Arr(Count - 1) As Long
                    For i = 0 To Count - 1
                        Arr(i) = ReadLong()
                    Next
                    Return Arr
                Case Else
                    Throw New InvalidDataException("不支持的 NBT 标签类型：" & TagType)
            End Select
        End Function

        Private Function ReadBytes(Count As Integer) As Byte()
            If Count < 0 OrElse Pos + Count > Data.Length Then Throw New EndOfStreamException()
            If Count = 0 Then Return New Byte() {}
            Dim B(Count - 1) As Byte
            Array.Copy(Data, Pos, B, 0, Count)
            Pos += Count
            Return B
        End Function

    End Class

#End Region

End Module
