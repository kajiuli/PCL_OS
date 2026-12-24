Imports System.IO
Imports System.IO.Compression
Imports System.Text

''' <summary>
''' 多人游戏列表（servers.dat）的读取与写入。
''' 用于把同步源里配置的服务器地址直接写进游戏的多开列表，省去玩家手动添加。
''' </summary>
Public Module ModServerList

#Region "NBT 数据模型"

    '完整的 NBT 标签种类，仅为读写 servers.dat 服务
    Private Const NbtEnd As Byte = 0
    Private Const NbtByte As Byte = 1
    Private Const NbtShort As Byte = 2
    Private Const NbtInt As Byte = 3
    Private Const NbtLong As Byte = 4
    Private Const NbtFloat As Byte = 5
    Private Const NbtDouble As Byte = 6
    Private Const NbtByteArray As Byte = 7
    Private Const NbtString As Byte = 8
    Private Const NbtList As Byte = 9
    Private Const NbtCompound As Byte = 10
    Private Const NbtIntArray As Byte = 11
    Private Const NbtLongArray As Byte = 12

    Private Class NbtTag
        Public TagType As Byte
        Public Name As String = ""
        Public Value As Object
        Public ChildType As Byte
        Public Children As New List(Of NbtTag)
    End Class

#End Region

#Region "对外入口"

    ''' <summary>
    ''' 确保服务器的多人游戏列表中存在这条记录。已有记录会保留，重复地址只更新名称。
    ''' 任何失败都只写日志，不影响启动。
    ''' </summary>
    Public Sub EnsureServer(PathIndie As String, Address As String, Optional Name As String = "服务器")
        If String.IsNullOrWhiteSpace(PathIndie) OrElse String.IsNullOrWhiteSpace(Address) Then Return
        Try
            Dim FullAddress As String = NormalizeAddress(Address)
            Dim FilePath As String = PathIndie & "servers.dat"
            Dim Root As NbtTag
            If IO.File.Exists(FilePath) Then
                Root = ReadServersDat(FilePath)
            Else
                Root = New NbtTag With {.TagType = NbtCompound}
            End If
            If Root Is Nothing Then Root = New NbtTag With {.TagType = NbtCompound}
            '定位 servers 列表
            Dim Servers As NbtTag = Nothing
            For Each Child In Root.Children
                If Child.Name = "servers" AndAlso Child.TagType = NbtList Then Servers = Child
            Next
            If Servers Is Nothing Then
                Servers = New NbtTag With {.TagType = NbtList, .Name = "servers", .ChildType = NbtCompound}
                Root.Children.Add(Servers)
            End If
            Servers.ChildType = NbtCompound
            '已存在就只更新名称，否则追加
            Dim Exists As Boolean = False
            For Each Item In Servers.Children
                If Item.TagType <> NbtCompound Then Continue For
                Dim IpTag As NbtTag = GetChild(Item, "ip")
                If IpTag Is Nothing OrElse IpTag.Value Is Nothing Then Continue For
                If NormalizeAddress(IpTag.Value.ToString) <> FullAddress Then Continue For
                Exists = True
                Dim NameTag As NbtTag = GetChild(Item, "name")
                If NameTag Is Nothing Then
                    Item.Children.Add(New NbtTag With {.TagType = NbtString, .Name = "name", .Value = Name})
                Else
                    NameTag.Value = Name
                End If
            Next
            If Not Exists Then
                Dim Entry As New NbtTag With {.TagType = NbtCompound}
                Entry.Children.Add(New NbtTag With {.TagType = NbtString, .Name = "name", .Value = Name})
                Entry.Children.Add(New NbtTag With {.TagType = NbtString, .Name = "ip", .Value = FullAddress})
                Entry.Children.Add(New NbtTag With {.TagType = NbtByte, .Name = "acceptTextures", .Value = CByte(1)})
                Servers.Children.Add(Entry)
            End If
            WriteServersDat(FilePath, Root)
            Logger.Info($"已写入多人游戏列表：{FullAddress}")
        Catch ex As Exception
            Logger.Warn(ex, "写入多人游戏列表失败")
        End Try
    End Sub

#End Region

#Region "地址处理"

    ''' <summary>
    ''' 补全默认端口，便于比对与展示。
    ''' </summary>
    Private Function NormalizeAddress(Address As String) As String
        Dim Text As String = Address.Trim
        If Text = "" Then Return ""
        If Not Text.Contains(":") Then Return Text & ":25565"
        Return Text
    End Function

    Private Function GetChild(Tag As NbtTag, Name As String) As NbtTag
        If Tag Is Nothing OrElse Tag.Children Is Nothing Then Return Nothing
        For Each Child In Tag.Children
            If Child.Name = Name Then Return Child
        Next
        Return Nothing
    End Function

#End Region

#Region "读取"

    Private Function ReadServersDat(FilePath As String) As NbtTag
        Dim Raw As Byte() = IO.File.ReadAllBytes(FilePath)
        If Raw.Length = 0 Then Return Nothing
        Dim Source As New MemoryStream(Raw)
        Dim Target As Stream = Source
        If Raw.Length > 2 AndAlso Raw(0) = &H1F AndAlso Raw(1) = &H8B Then
            Target = New GZipStream(Source, CompressionMode.Decompress)
        End If
        Using Reader As New BinaryReader(Target, New UTF8Encoding(False))
            Dim RootType As Byte = Reader.ReadByte()
            If RootType <> NbtCompound Then Throw New Exception("servers.dat 的根标签不是 Compound")
            Dim Root As New NbtTag With {.TagType = NbtCompound, .Name = ReadText(Reader)}
            ReadCompoundBody(Reader, Root)
            Return Root
        End Using
    End Function

    Private Sub ReadCompoundBody(Reader As BinaryReader, Tag As NbtTag)
        Do
            Dim ChildType As Byte = Reader.ReadByte()
            If ChildType = NbtEnd Then Exit Do
            Tag.Children.Add(ReadPayload(Reader, ChildType, ReadText(Reader)))
        Loop
    End Sub

    Private Function ReadPayload(Reader As BinaryReader, TagType As Byte, Name As String) As NbtTag
        Dim Result As New NbtTag With {.TagType = TagType, .Name = Name}
        Select Case TagType
            Case NbtByte
                Result.Value = Reader.ReadSByte()
            Case NbtShort
                Result.Value = Reader.ReadInt16()
            Case NbtInt
                Result.Value = Reader.ReadInt32()
            Case NbtLong
                Result.Value = Reader.ReadInt64()
            Case NbtFloat
                Result.Value = Reader.ReadSingle()
            Case NbtDouble
                Result.Value = Reader.ReadDouble()
            Case NbtByteArray
                Result.Value = Reader.ReadBytes(Reader.ReadInt32())
            Case NbtString
                Result.Value = ReadText(Reader)
            Case NbtList
                Result.ChildType = Reader.ReadByte()
                Dim Count As Integer = Reader.ReadInt32()
                For i = 1 To Count
                    Result.Children.Add(ReadPayload(Reader, Result.ChildType, ""))
                Next
            Case NbtCompound
                ReadCompoundBody(Reader, Result)
            Case NbtIntArray
                Dim Count As Integer = Reader.ReadInt32()
                If Count <= 0 Then
                    Result.Value = New Integer() {}
                Else
                    Dim Values(Count - 1) As Integer
                    For i = 0 To Count - 1
                        Values(i) = Reader.ReadInt32()
                    Next
                    Result.Value = Values
                End If
            Case NbtLongArray
                Dim Count As Integer = Reader.ReadInt32()
                If Count <= 0 Then
                    Result.Value = New Long() {}
                Else
                    Dim Values(Count - 1) As Long
                    For i = 0 To Count - 1
                        Values(i) = Reader.ReadInt64()
                    Next
                    Result.Value = Values
                End If
            Case Else
                Throw New Exception("未知的 NBT 标签类型：" & TagType)
        End Select
        Return Result
    End Function

    Private Function ReadText(Reader As BinaryReader) As String
        Dim Length As Integer = Reader.ReadUInt16()
        If Length = 0 Then Return ""
        Return Encoding.UTF8.GetString(Reader.ReadBytes(Length))
    End Function

#End Region

#Region "写入"

    Private Sub WriteServersDat(FilePath As String, Root As NbtTag)
        Using Buffer As New MemoryStream
            Using Compressed As New GZipStream(Buffer, CompressionMode.Compress, True)
                Using Writer As New BinaryWriter(Compressed, New UTF8Encoding(False))
                    WritePayload(Writer, Root, True)
                End Using
            End Using
            Dim Bytes As Byte() = Buffer.ToArray
            Dim Folder As String = IO.Path.GetDirectoryName(FilePath)
            If Not String.IsNullOrEmpty(Folder) AndAlso Not IO.Directory.Exists(Folder) Then IO.Directory.CreateDirectory(Folder)
            IO.File.WriteAllBytes(FilePath, Bytes)
        End Using
    End Sub

    ''' <summary>
    ''' 写入标签。IsRoot 为真时同时写入类型与空名称，列表内的元素则不写。
    ''' </summary>
    Private Sub WritePayload(Writer As BinaryWriter, Tag As NbtTag, Optional IsRoot As Boolean = False)
        '列表元素不写类型与名称，由外层统一写入
        Writer.Write(Tag.TagType)
        If Not IsRoot Then WriteText(Writer, Tag.Name) Else WriteText(Writer, "")
        Select Case Tag.TagType
            Case NbtByte
                Writer.Write(CByte(Tag.Value))
            Case NbtShort
                Writer.Write(CShort(Tag.Value))
            Case NbtInt
                Writer.Write(CInt(Tag.Value))
            Case NbtLong
                Writer.Write(CLng(Tag.Value))
            Case NbtFloat
                Writer.Write(CSng(Tag.Value))
            Case NbtDouble
                Writer.Write(CDbl(Tag.Value))
            Case NbtByteArray
                Dim Bytes As Byte() = CType(Tag.Value, Byte())
                Writer.Write(Bytes.Length)
                Writer.Write(Bytes)
            Case NbtString
                WriteText(Writer, If(Tag.Value Is Nothing, "", Tag.Value.ToString))
            Case NbtList
                Writer.Write(Tag.ChildType)
                Writer.Write(Tag.Children.Count)
                For Each Child In Tag.Children
                    WritePayloadValue(Writer, Child)
                Next
            Case NbtCompound
                For Each Child In Tag.Children
                    WritePayload(Writer, Child)
                Next
                Writer.Write(NbtEnd)
            Case NbtIntArray
                Dim Values As Integer() = CType(Tag.Value, Integer())
                Writer.Write(Values.Length)
                For Each Value In Values
                    Writer.Write(Value)
                Next
            Case NbtLongArray
                Dim Values As Long() = CType(Tag.Value, Long())
                Writer.Write(Values.Length)
                For Each Value In Values
                    Writer.Write(Value)
                Next
        End Select
    End Sub

    ''' <summary>
    ''' 写入列表元素：只有负载，没有类型与名称。
    ''' </summary>
    Private Sub WritePayloadValue(Writer As BinaryWriter, Tag As NbtTag)
        Select Case Tag.TagType
            Case NbtByte
                Writer.Write(CByte(Tag.Value))
            Case NbtShort
                Writer.Write(CShort(Tag.Value))
            Case NbtInt
                Writer.Write(CInt(Tag.Value))
            Case NbtLong
                Writer.Write(CLng(Tag.Value))
            Case NbtFloat
                Writer.Write(CSng(Tag.Value))
            Case NbtDouble
                Writer.Write(CDbl(Tag.Value))
            Case NbtByteArray
                Dim Bytes As Byte() = CType(Tag.Value, Byte())
                Writer.Write(Bytes.Length)
                Writer.Write(Bytes)
            Case NbtString
                WriteText(Writer, If(Tag.Value Is Nothing, "", Tag.Value.ToString))
            Case NbtList
                Writer.Write(Tag.ChildType)
                Writer.Write(Tag.Children.Count)
                For Each Child In Tag.Children
                    WritePayloadValue(Writer, Child)
                Next
            Case NbtCompound
                For Each Child In Tag.Children
                    WritePayload(Writer, Child)
                Next
                Writer.Write(NbtEnd)
            Case NbtIntArray
                Dim Values As Integer() = CType(Tag.Value, Integer())
                Writer.Write(Values.Length)
                For Each Value In Values
                    Writer.Write(Value)
                Next
            Case NbtLongArray
                Dim Values As Long() = CType(Tag.Value, Long())
                Writer.Write(Values.Length)
                For Each Value In Values
                    Writer.Write(Value)
                Next
        End Select
    End Sub

    Private Sub WriteText(Writer As BinaryWriter, Text As String)
        Dim Bytes As Byte() = If(Text = "", New Byte() {}, Encoding.UTF8.GetBytes(Text))
        Writer.Write(CUShort(Bytes.Length))
        Writer.Write(Bytes)
    End Sub

#End Region

End Module
