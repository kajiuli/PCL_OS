Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports Newtonsoft.Json.Linq

''' <summary>
''' MSLX Iota 客户端同步（PCL OS 1.3.2 行为）。
''' 负责同步源管理、差异扫描、更新执行、历史与诊断。
''' </summary>
Public Module ModIotaSync

    '跟随启动器自身版本号，避免常量写死导致更新判断失效
    Public ReadOnly IotaLauncherVersion As String = ModBase.VersionBaseName
    Private ReadOnly ConfigPath As String = Paths.Base & "PCL\IotaSync.json"
    Private ReadOnly HistoryPath As String = Paths.Base & "PCL\IotaSyncHistory.json"
    Private ReadOnly ConfigLock As New Object
    Private ReadOnly HistoryLock As New Object
    Private ReadOnly ManifestLock As New Object

    Private ManifestCache As New Dictionary(Of String, JObject)
    Private Cancellation As CancellationTokenSource
    Private LastFailed As String = ""

    '===== 服务器地址（固定在代码里，绝不写入配置文件）=====
    Private Const IotaAddress As String = "https://mslx.kajiuli.cn"

#Region "同步计划模型"

    Public Enum IotaPlanKind
        Added = 0
        Updated = 1
        Deleted = 2
        Conflict = 3
        Extra = 4
    End Enum

    Public Class IotaPlanItem
        ''' <summary>清单中的相对路径，始终使用 / 分隔。</summary>
        Public Path As String
        Public Kind As IotaPlanKind
        Public Size As Long
        Public Sha256 As String = ""
        Public LocalSha256 As String = ""
        Public Reason As String = ""
        ''' <summary>冲突项是否使用服务端版本覆盖本地。</summary>
        Public UseServer As Boolean = True
    End Class

    Public Class IotaSyncPlan
        Public SourceIndex As Integer = -1
        Public Source As JObject
        Public Manifest As JObject
        Public ReleaseId As String = ""
        Public InstanceName As String = ""
        Public InstancePath As String = ""
        Public Items As New List(Of IotaPlanItem)
        Public ExtraCount As Integer

        Public ReadOnly Property Pending As List(Of IotaPlanItem)
            Get
                Return Items.Where(Function(x) x.UseServer AndAlso
                                    (x.Kind = IotaPlanKind.Added OrElse x.Kind = IotaPlanKind.Updated OrElse
                                     x.Kind = IotaPlanKind.Conflict)).ToList()
            End Get
        End Property

        Public ReadOnly Property DeletedFiles As List(Of IotaPlanItem)
            Get
                Return Items.Where(Function(x) x.Kind = IotaPlanKind.Deleted).ToList()
            End Get
        End Property

        Public ReadOnly Property Conflicts As List(Of IotaPlanItem)
            Get
                Return Items.Where(Function(x) x.Kind = IotaPlanKind.Conflict).ToList()
            End Get
        End Property

        Public ReadOnly Property PendingBytes As Long
            Get
                Return Pending.Sum(Function(x) x.Size)
            End Get
        End Property

        Public ReadOnly Property HasChange As Boolean
            Get
                Return Pending.Count > 0 OrElse DeletedFiles.Count > 0
            End Get
        End Property
    End Class

    Public Class IotaSyncProgressEventArgs
        Inherits EventArgs
        Public Property Current As Integer
        Public Property Total As Integer
        Public Property File As String = ""
        Public Property BytesDone As Long
        Public Property BytesTotal As Long
        Public Property Speed As Double
    End Class

    Public Event IotaSyncProgressChanged(sender As Object, e As IotaSyncProgressEventArgs)

    Public Class IotaStateEntry
        Public Sha256 As String = ""
        Public LocalSha256 As String = ""
        Public KeepLocal As Boolean
    End Class

    Public Class IotaTestResult
        Public Ok As Boolean
        Public Latency As Integer
        Public InstanceName As String = ""
        Public Address As String = ""
        Public Message As String = ""
    End Class

#End Region

#Region "同步源配置"

    ''' <summary>读原始配置，不做“内置优先”去重。对账要用它，才能看见玩家那条并把它收归内置。</summary>
    Private Function LoadSourcesRaw() As JArray
        SyncLock ConfigLock
            Try
                If IO.File.Exists(ConfigPath) Then
                    Dim loaded = JArray.Parse(IO.File.ReadAllText(ConfigPath, Encoding.UTF8))
                    For Each item In loaded.OfType(Of JObject)()
                        item.Remove("address") '服务器地址只保存在代码里
                    Next
                    Return loaded
                End If
            Catch ex As Exception
                Logger.Warn(ex, "读取 Iota 同步源失败")
            End Try
            Return New JArray()
        End SyncLock
    End Function

    '内置码一个进程内读一次就够：exe 运行期间不会变，别每次刷新同步页都整份读一遍 exe
    Private BuiltinCodesCache As List(Of String) = Nothing
    Private Function GetBuiltinCodes() As List(Of String)
        If BuiltinCodesCache Is Nothing Then BuiltinCodesCache = ReadBuiltinSyncCodes(SelfExePath())
        Return BuiltinCodesCache
    End Function

    Public Function LoadSources() As JArray
        Dim Result = LoadSourcesRaw()
        '内置源是跟着 exe 走的：这一版 exe 里一个内置码都没有，就不该再显示内置源
        '（配置里那条留着不删，换回带码的版本它自己就回来了，绑定也不丢）
        If GetBuiltinCodes().Count = 0 Then Result = DropBuiltinSources(Result)
        Return DropShadowedByBuiltin(Result)
    End Function

    ''' <summary>去掉所有内置源（当前 exe 没带内置码时用）。</summary>
    Private Function DropBuiltinSources(sources As JArray) As JArray
        Try
            Dim Result As New JArray()
            For Each Item In sources
                Dim Obj = TryCast(Item, JObject)
                If Obj Is Nothing Then Continue For
                If Obj("builtin") IsNot Nothing AndAlso CBool(Obj("builtin")) Then Continue For
                Result.Add(Obj)
            Next
            Return Result
        Catch
            Return sources
        End Try
    End Function

    ''' <summary>
    ''' 同一个服务器既有内置源、玩家又自己加了一条时，以内置为准：
    ''' 玩家那条直接丢掉，列表里只留一条，免得同一个实例出现两行、还各同步一遍。
    ''' </summary>
    Private Function DropShadowedByBuiltin(sources As JArray) As JArray
        Try
            Dim BuiltinIds As New List(Of Integer)
            For Each Item In sources.OfType(Of JObject)()
                If Item("builtin") IsNot Nothing AndAlso CBool(Item("builtin")) AndAlso Item("instanceId") IsNot Nothing Then
                    Dim Id As Integer = CInt(Item("instanceId"))
                    If Not BuiltinIds.Contains(Id) Then BuiltinIds.Add(Id)
                End If
            Next
            If BuiltinIds.Count = 0 Then Return sources
            Dim Result As New JArray()
            For Each Item In sources
                Dim Obj = TryCast(Item, JObject)
                If Obj Is Nothing Then Continue For
                Dim IsBuiltin As Boolean = Obj("builtin") IsNot Nothing AndAlso CBool(Obj("builtin"))
                If Not IsBuiltin AndAlso Obj("instanceId") IsNot Nothing AndAlso BuiltinIds.Contains(CInt(Obj("instanceId"))) Then Continue For
                Result.Add(Obj)
            Next
            Return Result
        Catch
            Return sources
        End Try
    End Function

    Public Sub SaveSources(sources As JArray)
        SyncLock ConfigLock
            Try
                For Each item In sources.OfType(Of JObject)()
                    item.Remove("address") '不把服务器地址写进配置
                Next
                IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(ConfigPath))
                Dim temp = ConfigPath & ".new"
                IO.File.WriteAllText(temp, sources.ToString(Newtonsoft.Json.Formatting.Indented), Encoding.UTF8)
                If IO.File.Exists(ConfigPath) Then IO.File.Replace(temp, ConfigPath, Nothing) Else IO.File.Move(temp, ConfigPath)
            Catch ex As Exception
                Logger.Error(ex, "保存 Iota 同步源失败")
            End Try
        End SyncLock
    End Sub

    Public Function SourceMatches(left As JObject, right As JObject) As Boolean
        If left Is Nothing OrElse right Is Nothing Then Return False
        Return If(left("instanceId")?.ToString(), "") = If(right("instanceId")?.ToString(), "")
    End Function

    Public Sub RemoveSource(index As Integer)
        '整段持锁：启动对账在后台线程改同一份配置，不锁会把它刚加的源覆盖掉
        SyncLock ConfigLock
            Dim sources = LoadSources()
            If index < 0 OrElse index >= sources.Count Then Return
            sources.RemoveAt(index)
            SaveSources(sources)
        End SyncLock
        ClearManifestCache()
    End Sub

#Region "内置同步码"

    '启动器里内置了同步码的话，每次启动都按服务端给的列表对一次账：
    '一个码可能管着好几台服务器，服务端新开一台这里就自动多一个源，撤掉的自动摘掉。
    '对账只管“码属于内置集合”的那些源，玩家自己添加的源一律不碰。
    '整个过程在后台线程跑，失败（没网、码失效）就保留本地配置，下次启动再对。
    Public Sub EnsureBuiltinSyncSource()
        Try
            Dim Codes As List(Of String) = GetBuiltinCodes()
            '这一版 exe 没内置任何码（比如换回旧版本）：不碰玩家已有的内置源，
            '否则降级一次就把绑好的实例目录全丢了
            If Codes.Count = 0 Then Return
            '先问服务端要什么。这一步要联网、慢，所以不持配置锁，免得玩家这时点同步页被卡住
            Dim Wanted As New List(Of Tuple(Of String, Integer, String))
            Dim Managed As New List(Of String)
            For Each Code As String In Codes
                Try
                    Dim Info = IotaRequest(Code, "source")
                    Dim Got As New List(Of Tuple(Of String, Integer, String))
                    If Info("global") IsNot Nothing AndAlso CBool(Info("global")) AndAlso TypeOf Info("instances") Is JArray Then
                        For Each Item In DirectCast(Info("instances"), JArray).OfType(Of JObject)()
                            Dim Id As Integer = CInt(Item("instanceId"))
                            Got.Add(Tuple.Create(Code, Id, If(Item("instanceName")?.ToString(), "服务器 " & Id)))
                        Next
                    ElseIf Info("instanceId") IsNot Nothing Then
                        Dim Id As Integer = CInt(Info("instanceId"))
                        Got.Add(Tuple.Create(Code, Id, If(Info("instanceName")?.ToString(), "服务器 " & Id)))
                    End If
                    '码有效但服务端一台都没给（没发布/临时下架）：这个码不算进对账，
                    '否则本地已有的源会被当成“服务端已撤掉”全删掉
                    If Got.Count = 0 Then Continue For
                    Managed.Add(Code)
                    Wanted.AddRange(Got)
                Catch ex As Exception
                    '单个码失效不影响其他码；这个码的本地源也原样留着
                    Logger.Warn(ex, "内置同步码查询失败（第 " & (Codes.IndexOf(Code) + 1) & " 个）")
                End Try
            Next

            '读-改-写整段持锁：网络请求期间玩家可能手动加了源，不锁的话这次保存会把那条覆盖掉
            Dim Touched As Boolean = False
            SyncLock ConfigLock
                '这里读原始配置：玩家自己加过同服务器的那条要能看见，才能被收归内置并保住它的实例目录绑定
                Dim Sources = LoadSourcesRaw()
                Dim Changed As Boolean = False
                '0) 先清掉“旧版内置过、这一版已经不带”的源：换了码之后旧源不该永远赖在玩家列表里。
                '判断依据是 exe 里现存哪些码，跟这次查询成不成功无关，所以查询失败也不会误删
                For i = Sources.Count - 1 To 0 Step -1
                    Dim Stale = TryCast(Sources(i), JObject)
                    If Stale Is Nothing Then Continue For
                    If Stale("builtin") Is Nothing OrElse Not CBool(Stale("builtin")) Then Continue For
                    Dim StaleCode As String = If(Stale("code")?.ToString(), "")
                    If Not Codes.Contains(StaleCode) Then
                        Sources.RemoveAt(i)
                        Changed = True
                    End If
                Next
                '1) 服务端已经不给的实例：只摘内置源，玩家自己加的源一律不动
                For i = Sources.Count - 1 To 0 Step -1
                    Dim Existing = TryCast(Sources(i), JObject)
                    If Existing Is Nothing Then Continue For
                    If Existing("builtin") Is Nothing OrElse Not CBool(Existing("builtin")) Then Continue For
                    Dim ExistingCode As String = If(Existing("code")?.ToString(), "")
                    If Not Managed.Contains(ExistingCode) Then Continue For
                    Dim ExistingId As Integer = If(Existing("instanceId") Is Nothing, -1, CInt(Existing("instanceId")))
                    If Not Wanted.Any(Function(Item) Item.Item1 = ExistingCode AndAlso Item.Item2 = ExistingId) Then
                        Sources.RemoveAt(i)
                        Changed = True
                    End If
                Next
                '2) 服务端给出来的实例：没有就加，名字变了就改
                For Each Target In Wanted
                    Dim Found As JObject = Nothing
                    For Each Item In Sources.OfType(Of JObject)()
                        If String.Equals(Item("code")?.ToString(), Target.Item1, StringComparison.Ordinal) AndAlso
                           Item("instanceId") IsNot Nothing AndAlso CInt(Item("instanceId")) = Target.Item2 Then
                            Found = Item
                            Exit For
                        End If
                    Next
                    If Found Is Nothing Then
                        Sources.Add(New JObject From {
                            {"code", Target.Item1}, {"instanceId", Target.Item2},
                            {"instanceName", Target.Item3}, {"optional", New JObject()}, {"ignored", New JArray()},
                            {"instancePath", JValue.CreateNull()}, {"lastReleaseId", ""}, {"lastStatus", ""},
                            {"lastCheckedAt", ""}, {"lastSyncedAt", ""},
                            {"builtin", True}})
                        Changed = True
                    ElseIf Found("builtin") Is Nothing OrElse Not CBool(Found("builtin")) Then
                        '同一个服务器玩家自己先加过：内置优先，直接收归内置（实例目录绑定原样保留）
                        Found("builtin") = True
                        Found("code") = Target.Item1
                        Found("instanceName") = Target.Item3
                        Changed = True
                    ElseIf Found("instanceName")?.ToString() <> Target.Item3 Then
                        Found("instanceName") = Target.Item3
                        Changed = True
                    End If
                Next
                If Changed Then
                    '写回前再按“内置优先”去重一遍，别把同服务器的自定义那条又写回配置里
                    SaveSources(DropShadowedByBuiltin(Sources)) '里面也 SyncLock 同一个对象，可重入，不会自锁
                    Touched = True
                End If
            End SyncLock

            If Not Touched Then Return
            ClearManifestCache()
            Logger.Info("已按内置同步码更新同步源列表")
            '同步页开着才刷新；没开的话玩家进去时自己会读配置
            If FrmIota IsNot Nothing Then RunInUi(Sub() IotaRefreshAll())
        Catch ex As Exception
            Logger.Warn(ex, "按内置同步码更新同步源失败")
        End Try
    End Sub

    Private Function SelfExePath() As String
        Try
            Return Process.GetCurrentProcess().MainModule.FileName
        Catch
            Return ""
        End Try
    End Function

#End Region

    ''' <summary>保存单个同步源上的某个属性（用于 instancePath、lastStatus 等）。</summary>
    Public Sub SaveSourceProperty(source As JObject, name As String, value As JToken)
        If source Is Nothing Then Return
        source(name) = value
        SyncLock ConfigLock
            Dim sources = LoadSources()
            Dim replaced As Boolean = False
            For i = 0 To sources.Count - 1
                If SourceMatches(DirectCast(sources(i), JObject), source) Then
                    sources(i) = source
                    replaced = True
                    Exit For
                End If
            Next
            If Not replaced Then sources.Add(source)
            SaveSources(sources)
        End SyncLock
    End Sub

    Public Sub SaveOptionalSelections(source As JObject, selections As JObject)
        SaveSourceProperty(source, "optional", If(selections, New JObject()))
    End Sub

    Public Function GetOptionalSelections(source As JObject) As JObject
        Dim optionalSel = TryCast(source("optional"), JObject)
        If optionalSel Is Nothing Then
            optionalSel = New JObject()
            source("optional") = optionalSel
        End If
        Return optionalSel
    End Function

    Public Sub SaveIgnoredSelections(source As JObject, rules As IEnumerable(Of String))
        Dim arr As New JArray()
        For Each rule In rules
            arr.Add(rule)
        Next
        SaveSourceProperty(source, "ignored", arr)
    End Sub

    Public Function GetIgnoredRules(source As JObject) As List(Of String)
        Dim ignored = TryCast(source("ignored"), JArray)
        If ignored Is Nothing Then Return New List(Of String)
        Return ignored.Select(Function(x) x.ToString()).Where(Function(x) Not String.IsNullOrWhiteSpace(x)).ToList()
    End Function

    Public Function IsIgnored(relative As String, rules As List(Of String)) As Boolean
        For Each rule In rules
            If IotaMatchRule(relative, rule) Then Return True
        Next
        Return False
    End Function

    Private Function IotaMatchRule(relative As String, rule As String) As Boolean
        If String.IsNullOrWhiteSpace(rule) Then Return False
        rule = rule.Replace("\"c, "/"c).Trim()
        If rule.EndsWith("/") Then Return relative.StartsWith(rule, StringComparison.OrdinalIgnoreCase)
        If Not rule.Contains("*") AndAlso Not rule.Contains("?") Then
            Return String.Equals(relative, rule, StringComparison.OrdinalIgnoreCase)
        End If
        Dim pattern = "^" & RegularExpressions.Regex.Escape(rule).Replace("\*", ".*").Replace("\?", ".") & "$"
        Return RegularExpressions.Regex.IsMatch(relative, pattern, RegularExpressions.RegexOptions.IgnoreCase)
    End Function

    ''' <summary>解析同步源对应的实例目录，始终以 \ 结尾。未绑定时返回空字符串。</summary>
    Public Function ResolveInstancePath(source As JObject) As String
        If source Is Nothing Then Return ""
        Dim bound = If(source("instancePath")?.ToString(), "")
        If Not String.IsNullOrWhiteSpace(bound) Then Return bound.TrimEnd("\"c) & "\"
        Dim name = If(source("instanceName")?.ToString(), "")
        If String.IsNullOrWhiteSpace(name) OrElse String.IsNullOrWhiteSpace(McFolderSelected) Then Return ""
        Dim path = McFolderSelected & "versions\" & name & "\"
        Return If(IO.Directory.Exists(path), path, "")
    End Function

    Public Sub BindSourcePath(source As JObject)
        If source Is Nothing Then Return
        Dim current = ResolveInstancePath(source)
        Dim input = MyMsgBoxInput("绑定实例目录",
            "同步只会写入这个目录。留空则按服务器实例名自动匹配 versions 文件夹。" & vbCrLf &
            "提示：可以填写任意由 PCL 管理的实例目录，例如 D:\MC\versions\服务器名\",
            current.TrimEnd("\"c), Nothing, "D:\MC\versions\服务器名\")
        If input Is Nothing Then Return
        input = input.Trim()
        If input = "" Then
            SaveSourceProperty(source, "instancePath", JValue.CreateNull())
            Hint("已改为按实例名自动匹配。", HintType.Green)
            Return
        End If
        If Not IO.Directory.Exists(input) Then
            MyMsgBox("目录不存在：" & input, "绑定失败", IsWarn:=True)
            Return
        End If
        SaveSourceProperty(source, "instancePath", input.TrimEnd("\"c) & "\")
        Hint("已绑定实例目录。", HintType.Green)
    End Sub

    Public Sub AddSourceInteractive()
        Dim code = MyMsgBoxInput("添加同步源",
            "请输入服主提供给你的同步码。", "", Nothing, "同步码")
        If String.IsNullOrWhiteSpace(code) Then Return
        code = code.Trim()
        '网络部分全部丢到后台：这几步每步都要请求服务端，无网时最坏要重试好几轮，
        '放在 UI 线程上会把整个启动器冻住，玩家只会觉得"点了没反应"
        RunInNewThread(
            Sub()
                Try
                    Dim info = IotaRequest(code, "source")
                    Dim instanceId As Integer
                    Dim instanceName As String
                    If info("global") IsNot Nothing AndAlso CBool(info("global")) AndAlso TypeOf info("instances") Is JArray Then
                        Dim available = DirectCast(info("instances"), JArray).OfType(Of JObject)().ToList()
                        If available.Count = 0 Then Throw New Exception("统一同步码当前没有可用的已发布实例。")
                        '让玩家选服务器这一步必须回 UI 线程弹框，选完再回后台继续请求
                        Dim chosen As Integer = RunInUiWait(
                            Function() As Integer
                                Dim choices As New List(Of IMyRadio)
                                For Each item In available
                                    choices.Add(New MyRadioBox With {.Text = item("instanceName").ToString()})
                                Next
                                Dim selected = MyMsgBoxSelect(choices, "选择同步服务器", "添加", "取消")
                                Return If(selected Is Nothing, -1, selected.Value)
                            End Function)
                        If chosen < 0 Then Return
                        Dim picked = available(chosen)
                        instanceId = CInt(picked("instanceId"))
                        instanceName = picked("instanceName").ToString()
                        info = IotaRequest(code, "source", instanceId)
                    Else
                        If info("instanceId") Is Nothing Then Throw New Exception("同步服务没有返回有效的服务器实例。")
                        instanceId = CInt(info("instanceId"))
                        instanceName = If(info("instanceName")?.ToString(), "服务器 " & instanceId)
                    End If
                    Dim manifest = IotaRequest(code, "manifest", instanceId)
                    '读-改-写整段持锁：启动对账也在后台改这份配置，不锁会互相覆盖
                    Dim Already As Boolean = False
                    SyncLock ConfigLock
                        Dim sources = LoadSources()
                        '同一台服务器已经在列表里（多半是内置那条）：玩家这条就不写了
                        For Each Existing In sources.OfType(Of JObject)()
                            If Existing("instanceId") IsNot Nothing AndAlso CInt(Existing("instanceId")) = instanceId Then
                                Already = True
                                Exit For
                            End If
                        Next
                        If Not Already Then
                            Dim source As New JObject From {
                                {"code", code}, {"instanceId", instanceId},
                                {"instanceName", instanceName}, {"optional", New JObject()}, {"ignored", New JArray()},
                                {"instancePath", JValue.CreateNull()}, {"lastReleaseId", ""}, {"lastStatus", ""},
                                {"lastCheckedAt", ""}, {"lastSyncedAt", ""}}
                            sources.Add(source)
                            SaveSources(sources)
                        End If
                    End SyncLock
                    If Already Then
                        RunInUi(Sub() MyMsgBox("这个服务器已经在列表里了，不用重复添加。", "添加同步源"))
                        Return
                    End If
                    ClearManifestCache()
                    '后面的判断和弹框回到 UI 线程
                    RunInUi(
                        Sub()
                            Try
                                Dim versionFolder = McFolderSelected & "versions\" & instanceName & "\"
                                If Not IO.Directory.Exists(versionFolder) AndAlso MyMsgBox(
                                    "已添加服务器：" & instanceName & vbCrLf &
                                    $"是否立即安装 Minecraft {manifest("minecraftVersion")} 与 {manifest("loader")}？",
                                    "首次安装", "立即安装", "稍后") = 1 Then
                                    Dim request As New McInstallRequest With {
                                        .NewInstanceName = instanceName, .VersionFolder = versionFolder,
                                        .MinecraftName = manifest("minecraftVersion").ToString()}
                                    Select Case manifest("loader")?.ToString().ToLowerInvariant()
                                        Case "forge" : request.ForgeVersion = manifest("loaderVersion").ToString()
                                        Case "neoforge" : request.NeoForgeVersion = manifest("loaderVersion").ToString()
                                        Case "fabric" : request.FabricVersion = manifest("loaderVersion").ToString()
                                        Case "quilt" : request.QuiltVersion = manifest("loaderVersion").ToString()
                                    End Select
                                    IO.Directory.CreateDirectory(versionFolder & "PCL\")
                                    WriteIni(versionFolder & "PCL\Setup.ini", "VersionArgumentIndie", "1")
                                    If Not String.IsNullOrWhiteSpace(manifest("serverAddress")?.ToString()) Then
                                        WriteIni(versionFolder & "PCL\Setup.ini", "VersionServerEnter", manifest("serverAddress").ToString())
                                    End If
                                    McInstall(request)
                                Else
                                    MyMsgBox("同步源添加成功，可以前往 设置 → 同步 查看详情。", "PCL OS")
                                End If
                            Catch ex As Exception
                                Logger.Warn(ex, "添加同步源后的后续处理失败")
                            End Try
                        End Sub)
                Catch ex As Exception
                    RunInUi(Sub() MyMsgBox("无法连接同步源：" & ex.Message, "添加失败", IsWarn:=True))
                End Try
            End Sub, "Iota Add Source")
    End Sub

    Public Sub ManageSourcesInteractive()
        Dim sources = LoadSources()
        If sources.Count = 0 Then
            MyMsgBox("尚未添加同步源。", "PCL OS")
            Return
        End If
        Dim text = String.Join(vbCrLf, sources.Select(Function(x, i) $"{i + 1}. {x("instanceName")}"))
        If MyMsgBox(text & vbCrLf & vbCrLf & "是否清空全部同步源？", "同步源管理", "保留", "全部清空") = 2 Then
            SaveSources(New JArray())
            ClearManifestCache()
        End If
    End Sub

    Public Sub CheckIotaLauncherUpdate()
        Try
            Dim list As JArray
            Using client As New HttpClient()
                client.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-OS/" & IotaLauncherVersion)
                list = JArray.Parse(client.GetStringAsync("https://api.github.com/repos/kajiuli/pcl_os/releases?per_page=30").Result)
            End Using
            '只认 OS-x.y.z 这种新标签
            Dim best As JObject = Nothing
            Dim bestVersion As Version = Nothing
            For Each item In list.OfType(Of JObject)()
                If item("draft") IsNot Nothing AndAlso CBool(item("draft")) Then Continue For
                Dim tag = If(item("tag_name")?.ToString(), "")
                If Not tag.Trim().StartsWith("os-", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim parsed As Version = Nothing
                If Not Version.TryParse(CleanVersionTag(tag), parsed) Then Continue For
                '没挂 exe 附件的发布视为已撤回：作者删掉 exe 就是不想让人再下这个版本
                If PickLauncherAsset(item) Is Nothing Then Continue For
                If bestVersion Is Nothing OrElse parsed > bestVersion Then
                    bestVersion = parsed
                    best = item
                End If
            Next
            If best Is Nothing OrElse bestVersion Is Nothing Then Return
            If bestVersion <= New Version(IotaLauncherVersion) Then Return
            Dim notes = best("body")?.ToString()
            If notes IsNot Nothing AndAlso notes.Length > 300 Then notes = notes.Substring(0, 300) & "…"

            '挑出发布里的 exe 附件，能直链下载就不必让人去发布页自己点
            Dim asset = PickLauncherAsset(best)
            If asset Is Nothing Then
                If MyMsgBox($"发现 PCL OS 正式版 {bestVersion}。" & vbCrLf & notes,
                            "启动器更新", "前往 GitHub 下载", "稍后") = 1 Then
                    OpenWebsite(If(best("html_url")?.ToString(), "https://github.com/kajiuli/pcl_os/releases"))
                End If
                Return
            End If

            Dim assetName = If(asset("name")?.ToString(), "Plain Craft Launcher OS.exe")
            Dim assetSize As Long = 0
            If asset("size") IsNot Nothing Then Long.TryParse(asset("size").ToString(), assetSize)
            Dim sizeText = If(assetSize > 0, "（" & FormatIotaSize(assetSize) & "）", "")
            If MyMsgBox($"发现 PCL OS 正式版 {bestVersion}。" & vbCrLf & notes & vbCrLf & vbCrLf &
                        "是否现在下载？下载完会放在下载文件夹里，关掉当前启动器再打开新文件即可。" & vbCrLf &
                        assetName & sizeText,
                        "启动器更新", "立即下载", "稍后") <> 1 Then Return

            Dim url = asset("browser_download_url")?.ToString()
            If String.IsNullOrWhiteSpace(url) Then
                OpenWebsite(If(best("html_url")?.ToString(), "https://github.com/kajiuli/pcl_os/releases"))
                Return
            End If

            '窗口必须在 UI 线程创建
            Dim win = RunInUiWait(Of MyDownloadWindow)(Function()
                                      Dim dialog As New MyDownloadWindow(url, assetName, assetSize)
                                      dialog.ShowDialog()
                                      Return dialog
                                  End Function)
            If win Is Nothing Then Return
            If win.SavedFilePath <> "" Then
                If MyMsgBox("已下载到：" & vbCrLf & win.SavedFilePath & vbCrLf & vbCrLf &
                            "关闭当前启动器后，打开这个新文件就是新版本了。",
                            "下载完成", "打开所在文件夹", "好的") = 1 Then
                    Try
                        Process.Start("explorer.exe", "/select,""" & win.SavedFilePath & """")
                    Catch ex As Exception
                        Logger.Warn(ex, "打开下载文件夹失败")
                    End Try
                End If
            ElseIf Not win.Canceled AndAlso win.LastError <> "" Then
                If MyMsgBox("下载没有完成：" & vbCrLf & win.LastError & vbCrLf & vbCrLf & "要不要改为前往 GitHub 手动下载？",
                            "下载失败", "前往 GitHub", "算了", IsWarn:=True) = 1 Then
                    OpenWebsite(If(best("html_url")?.ToString(), "https://github.com/kajiuli/pcl_os/releases"))
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "检查 GitHub 上的 PCL OS 更新失败")
        End Try
    End Sub

    ''' <summary>从 Release 附件里挑出启动器 exe，优先名字带 Plain Craft Launcher 的。</summary>
    Private Function PickLauncherAsset(release As JObject) As JObject
        Dim assets = TryCast(release("assets"), JArray)
        If assets Is Nothing Then Return Nothing
        Dim fallback As JObject = Nothing
        For Each item In assets.OfType(Of JObject)()
            Dim name = If(item("name")?.ToString(), "")
            If Not name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) Then Continue For
            If String.IsNullOrWhiteSpace(item("browser_download_url")?.ToString()) Then Continue For
            If name.IndexOf("Plain Craft Launcher", StringComparison.OrdinalIgnoreCase) >= 0 Then Return item
            If fallback Is Nothing Then fallback = item
        Next
        Return fallback
    End Function

    ''' <summary>启动器更新包放哪：优先下载文件夹，其次桌面，再不行放临时目录。</summary>
    Public Function GetUpdateDownloadFolder() As String
        Try
            Dim downloads = IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
            If IO.Directory.Exists(downloads) Then Return downloads
        Catch ex As Exception
            Logger.Warn(ex, "读取下载文件夹失败")
        End Try
        Try
            Dim desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            If Not String.IsNullOrWhiteSpace(desktop) AndAlso IO.Directory.Exists(desktop) Then Return desktop
        Catch ex As Exception
            Logger.Warn(ex, "读取桌面路径失败")
        End Try
        Return PathTemp
    End Function

    ''' <summary>把 Release 附件名清洗成安全的本地文件名。</summary>
    Public Function SafeUpdateFileName(name As String) As String
        Dim result = If(String.IsNullOrWhiteSpace(name), "Plain Craft Launcher OS.exe", name.Trim())
        For Each bad In IO.Path.GetInvalidFileNameChars()
            result = result.Replace(bad, "_"c)
        Next
        If Not result.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) Then result &= ".exe"
        Return result
    End Function

#End Region

#Region "清单与计划"

    Public Sub ClearManifestCache()
        SyncLock ManifestLock
            ManifestCache.Clear()
        End SyncLock
    End Sub

    Public Function GetSourceManifest(source As JObject) As JObject
        Dim key = If(source("instanceId")?.ToString(), "")
        SyncLock ManifestLock
            If ManifestCache.ContainsKey(key) Then Return ManifestCache(key)
        End SyncLock
        Dim manifest = IotaRequest(source("code").ToString(), "manifest", CInt(source("instanceId")))
        SyncLock ManifestLock
            ManifestCache(key) = manifest
        End SyncLock
        Return manifest
    End Function

    ''' <summary>按可选内容与忽略规则筛选出本次需要参与同步的远端文件。</summary>
    Public Function SelectRemoteFiles(manifest As JObject, source As JObject) As List(Of JObject)
        Dim result As New List(Of JObject)
        Dim files = TryCast(manifest("files"), JArray)
        If files Is Nothing Then Return result
        Dim optionalSel = GetOptionalSelections(source)
        Dim rules = GetIgnoredRules(source)
        For Each item In files.OfType(Of JObject)()
            Dim relative = item("path").ToString().Replace("\"c, "/"c)
            If IsIgnored(relative, rules) Then Continue For
            Dim side = If(item("side") Is Nothing, 0, CInt(item("side")))
            If side = 1 Then
                If optionalSel(relative) IsNot Nothing AndAlso Not CBool(optionalSel(relative)) Then Continue For
            ElseIf side <> 0 Then
                Continue For
            End If
            result.Add(item)
        Next
        Return result
    End Function

    ''' <summary>返回当前实例的可选内容列表（用于同步页勾选）。</summary>
    Public Function GetOptionalFiles(manifest As JObject, source As JObject) As List(Of JObject)
        Dim result As New List(Of JObject)
        Dim files = TryCast(manifest("files"), JArray)
        If files Is Nothing Then Return result
        For Each item In files.OfType(Of JObject)()
            If If(item("side") Is Nothing, 0, CInt(item("side"))) = 1 Then result.Add(item)
        Next
        Return result
    End Function

    Public Function BuildSyncPlan(sourceIndex As Integer) As IotaSyncPlan
        Dim sources = LoadSources()
        If sourceIndex < 0 OrElse sourceIndex >= sources.Count Then Throw New Exception("同步源已不存在，请刷新列表")
        Return BuildSyncPlan(DirectCast(sources(sourceIndex), JObject), sourceIndex)
    End Function

    Public Function BuildSyncPlan(source As JObject, Optional sourceIndex As Integer = -1) As IotaSyncPlan
        Dim plan As New IotaSyncPlan With {.SourceIndex = sourceIndex, .Source = source}
        plan.InstanceName = If(source("instanceName")?.ToString(), "未命名实例")
        plan.InstancePath = ResolveInstancePath(source)
        If plan.InstancePath = "" Then Throw New Exception("还没有绑定 Minecraft 实例目录，请先在同步页绑定。")
        If Not IO.Directory.Exists(plan.InstancePath) Then Throw New Exception("绑定的 Minecraft 实例目录不存在：" & plan.InstancePath)
        Dim manifest = GetSourceManifest(source)
        plan.Manifest = manifest
        plan.ReleaseId = If(manifest("releaseId")?.ToString(), "")
        Dim remote = SelectRemoteFiles(manifest, source)
        Dim state = LoadSyncState(plan.InstancePath)
        Dim stateFiles = TryCast(state("files"), JObject)
        If stateFiles Is Nothing Then stateFiles = New JObject()

        For Each item In remote
            Dim relative = item("path").ToString().Replace("\"c, "/"c)
            Dim expected = item("sha256").ToString().ToLowerInvariant()
            Dim size As Long = If(item("size") Is Nothing, 0L, CLng(item("size")))
            Dim target = SafeTargetPath(plan.InstancePath, relative)
            If Not IO.File.Exists(target) Then
                plan.Items.Add(New IotaPlanItem With {.Path = relative, .Kind = IotaPlanKind.Added, .Size = size,
                                                      .Sha256 = expected, .Reason = "本地缺失"})
                Continue For
            End If
            Dim localSha = Sha256(target)
            If localSha = expected Then Continue For
            Dim entry = ReadStateEntry(stateFiles, relative)
            If entry.Sha256 <> "" Then
                If localSha = entry.Sha256 Then
                    plan.Items.Add(New IotaPlanItem With {.Path = relative, .Kind = IotaPlanKind.Updated, .Size = size,
                                                          .Sha256 = expected, .LocalSha256 = localSha,
                                                          .Reason = "服务端已更新"})
                Else
                    plan.Items.Add(New IotaPlanItem With {.Path = relative, .Kind = IotaPlanKind.Conflict, .Size = size,
                                                          .Sha256 = expected, .LocalSha256 = localSha,
                                                          .Reason = "本地文件在上次同步后被修改"})
                End If
            ElseIf entry.KeepLocal AndAlso localSha = entry.LocalSha256 Then
                plan.Items.Add(New IotaPlanItem With {.Path = relative, .Kind = IotaPlanKind.Conflict, .Size = size,
                                                      .Sha256 = expected, .LocalSha256 = localSha, .UseServer = False,
                                                      .Reason = "此前选择保留本地版本"})
            Else
                plan.Items.Add(New IotaPlanItem With {.Path = relative, .Kind = IotaPlanKind.Conflict, .Size = size,
                                                      .Sha256 = expected, .LocalSha256 = localSha,
                                                      .Reason = "本地已有同名未托管文件"})
            End If
        Next

        '服务端已删除的托管文件
        Dim remotePaths As New HashSet(Of String)(remote.Select(Function(x) x("path").ToString().Replace("\"c, "/"c)))
        Dim manifestPaths As New HashSet(Of String)
        Dim manifestFiles = TryCast(manifest("files"), JArray)
        If manifestFiles IsNot Nothing Then
            For Each item In manifestFiles.OfType(Of JObject)()
                manifestPaths.Add(item("path").ToString().Replace("\"c, "/"c))
            Next
        End If
        For Each propertyItem In stateFiles.Properties()
            Dim relative = propertyItem.Name
            If remotePaths.Contains(relative) OrElse manifestPaths.Contains(relative) Then Continue For
            Dim target = SafeTargetPath(plan.InstancePath, relative)
            If Not IO.File.Exists(target) Then Continue For
            Dim entry = ReadStateEntry(stateFiles, relative)
            If entry.Sha256 = "" Then Continue For
            Dim localSha = Sha256(target)
            If localSha = entry.Sha256 Then
                plan.Items.Add(New IotaPlanItem With {.Path = relative, .Kind = IotaPlanKind.Deleted,
                                                      .LocalSha256 = localSha, .Reason = "服务端已删除"})
            Else
                plan.Items.Add(New IotaPlanItem With {.Path = relative, .Kind = IotaPlanKind.Extra,
                                                      .LocalSha256 = localSha,
                                                      .Reason = "服务端已删除，但本地文件后来被修改"})
            End If
        Next

        '玩家自行添加的文件
        Dim known As New HashSet(Of String)(remotePaths)
        For Each propertyItem In stateFiles.Properties()
            known.Add(propertyItem.Name)
        Next
        plan.ExtraCount = CountLocalExtras(plan.InstancePath, known)
        Return plan
    End Function

    Private Function CountLocalExtras(root As String, known As ICollection(Of String)) As Integer
        Dim count As Integer = 0
        Try
            For Each file In IO.Directory.EnumerateFiles(root, "*", IO.SearchOption.AllDirectories)
                If count > 20000 Then Exit For
                Dim relative = file.Substring(root.Length).Replace("\"c, "/"c)
                If relative.EndsWith(".iota-downloading") OrElse relative = ".iota-sync-state.json" Then Continue For
                '只统计玩家自行放入的 Mod，避免把日志、存档等算进来
                If Not relative.StartsWith("mods/") Then Continue For
                If Not known.Contains(relative) Then count += 1
            Next
        Catch ex As Exception
            Logger.Warn(ex, "统计玩家自行添加的文件失败")
        End Try
        Return count
    End Function

    Public Function SyncPlanSummary(plan As IotaSyncPlan) As String
        If plan Is Nothing Then Return "尚未扫描"
        Dim added = plan.Pending.Where(Function(x) x.Kind = IotaPlanKind.Added).Count()
        Dim updated = plan.Pending.Where(Function(x) x.Kind = IotaPlanKind.Updated).Count()
        Dim conflicts = plan.Conflicts.Where(Function(x) x.UseServer).Count()
        Dim keptConflicts = plan.Conflicts.Where(Function(x) Not x.UseServer).Count()
        Dim deleted = plan.DeletedFiles.Count
        Return $"新增 {added} · 更新 {updated} · 服务端删除 {deleted} · 冲突待覆盖 {conflicts} · 冲突保留本地 {keptConflicts} · 玩家新增 {plan.ExtraCount}"
    End Function

#End Region

#Region "状态与历史"

    Public Function LoadSyncState(instancePath As String) As JObject
        Dim path = IO.Path.Combine(instancePath, ".iota-sync-state.json")
        Try
            If IO.File.Exists(path) Then
                Dim parsed = JObject.Parse(IO.File.ReadAllText(path, Encoding.UTF8))
                If parsed("files") IsNot Nothing Then Return parsed
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取 Iota 同步状态失败，将重新建立状态")
        End Try
        Return New JObject From {{"releaseId", ""}, {"files", New JObject()}}
    End Function

    Private Function ReadStateEntry(stateFiles As JObject, relative As String) As IotaStateEntry
        Dim entry As New IotaStateEntry
        Dim token = stateFiles(relative)
        If token Is Nothing Then Return entry
        If token.Type = JTokenType.String Then
            entry.Sha256 = token.ToString().ToLowerInvariant()
            Return entry
        End If
        If token.Type = JTokenType.Object Then
            Dim obj = DirectCast(token, JObject)
            entry.Sha256 = If(obj("sha256")?.ToString(), "").ToLowerInvariant()
            entry.LocalSha256 = If(obj("localSha256")?.ToString(), "").ToLowerInvariant()
            entry.KeepLocal = obj("keepLocal") IsNot Nothing AndAlso CBool(obj("keepLocal"))
        End If
        Return entry
    End Function

    Private Sub SavePlanState(plan As IotaSyncPlan, synced As Dictionary(Of String, String), deleted As List(Of String))
        Try
            Dim statePath = IO.Path.Combine(plan.InstancePath, ".iota-sync-state.json")
            Dim state = LoadSyncState(plan.InstancePath)
            Dim files = TryCast(state("files"), JObject)
            If files Is Nothing Then
                files = New JObject()
                state("files") = files
            End If
            For Each pair In synced
                files(pair.Key) = New JObject From {{"sha256", pair.Value}, {"localSha256", pair.Value}}
            Next
            For Each relative In deleted
                files.Remove(relative)
            Next
            For Each item In plan.Items.Where(Function(x) x.Kind = IotaPlanKind.Conflict AndAlso Not x.UseServer)
                files(item.Path) = New JObject From {
                    {"sha256", ""}, {"localSha256", item.LocalSha256}, {"keepLocal", True}}
            Next
            Dim result As New JObject From {
                {"releaseId", plan.ReleaseId},
                {"syncedAt", Date.Now.ToString("yyyy-MM-dd HH:mm:ss")},
                {"files", files}}
            IO.File.WriteAllText(statePath, result.ToString(Newtonsoft.Json.Formatting.Indented), Encoding.UTF8)
        Catch ex As Exception
            Logger.Error(ex, "保存 Iota 同步状态失败")
        End Try
    End Sub

    Public Function LoadIotaHistory() As JArray
        SyncLock HistoryLock
            Try
                If IO.File.Exists(HistoryPath) Then Return JArray.Parse(IO.File.ReadAllText(HistoryPath, Encoding.UTF8))
            Catch ex As Exception
                Logger.Warn(ex, "读取 Iota 同步历史失败")
            End Try
            Return New JArray()
        End SyncLock
    End Function

    Public Sub AppendHistory(plan As IotaSyncPlan, result As String, fileCount As Integer, bytes As Long, message As String)
        SyncLock HistoryLock
            Try
                Dim history = LoadIotaHistory()
                Dim sourceName As String = ""
                Dim releaseId As String = ""
                If plan IsNot Nothing Then
                    releaseId = If(plan.ReleaseId, "")
                    If plan.Source IsNot Nothing Then
                        sourceName = If(plan.Source("instanceName")?.ToString(), "")
                    End If
                End If
                history.Add(New JObject From {
                    {"time", Date.Now.ToString("yyyy-MM-dd HH:mm:ss")},
                    {"source", sourceName},
                    {"releaseId", releaseId},
                    {"result", result},
                    {"fileCount", fileCount},
                    {"bytes", bytes},
                    {"message", message}})
                While history.Count > 50
                    history.RemoveAt(0)
                End While
                IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(HistoryPath))
                IO.File.WriteAllText(HistoryPath, history.ToString(Newtonsoft.Json.Formatting.Indented), Encoding.UTF8)
            Catch ex As Exception
                Logger.Warn(ex, "写入 Iota 同步历史失败")
            End Try
        End SyncLock
    End Sub

    Private Sub UpdateSourceRuntime(source As JObject, status As String, releaseId As String, synced As Boolean)
        If source Is Nothing Then Return
        source("lastStatus") = status
        source("lastCheckedAt") = Date.Now.ToString("yyyy-MM-dd HH:mm:ss")
        If releaseId <> "" Then source("lastReleaseId") = releaseId
        If synced Then source("lastSyncedAt") = Date.Now.ToString("yyyy-MM-dd HH:mm:ss")
        SaveSourceProperty(source, "lastStatus", status)
    End Sub

#End Region

#Region "同步执行"

    Public Sub CancelIotaSync()
        Try
            If Cancellation IsNot Nothing Then Cancellation.Cancel()
        Catch ex As Exception
            Logger.Warn(ex, "取消 Iota 同步失败")
        End Try
    End Sub

    Public Function GetLastFailedSource() As String
        Return LastFailed
    End Function

    ''' <summary>
    ''' 启动阶段同步时把「正在做什么、做到多少」汇报给启动界面，为 Nothing 时不汇报。
    ''' </summary>
    Friend IotaLaunchStage As Action(Of String, Double) = Nothing

    Private Sub ReportSyncProgress(current As Integer, total As Integer, file As String,
                                   bytesDone As Long, bytesTotal As Long, speed As Double)
        Try
            RaiseEvent IotaSyncProgressChanged(Nothing, New IotaSyncProgressEventArgs With {
                .Current = current, .Total = total, .File = If(file, ""),
                .BytesDone = bytesDone, .BytesTotal = bytesTotal, .Speed = speed})
        Catch ex As Exception
            Logger.Warn(ex, "汇报 Iota 同步进度失败")
        End Try
        '启动界面的阶段文案与进度
        Try
            If IotaLaunchStage IsNot Nothing AndAlso total > 0 AndAlso current > 0 Then
                Dim ratio As Double = Math.Min(1.0, current / total)
                Dim text As String = $"同步文件 {current}/{total}（{ratio * 100:0}%）"
                IotaLaunchStage(text, 0.3 + 0.65 * ratio)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "汇报启动同步进度失败")
        End Try
    End Sub

    ''' <summary>执行同步计划，返回处理的文件数。</summary>
    Public Function ExecuteSync(plan As IotaSyncPlan, Optional isManual As Boolean = True) As Integer
        If plan Is Nothing Then Return 0
        Dim pending = plan.Pending
        Dim deletes = plan.DeletedFiles
        If pending.Count = 0 AndAlso deletes.Count = 0 Then Return 0
        Cancellation = New CancellationTokenSource()
        Dim token = Cancellation.Token
        LastFailed = ""
        '启动阶段的自动同步也要让同步页的「取消同步」可用
        ModIotaUI.IotaSetBusy(True)
        Dim bytesTotal = plan.PendingBytes
        Dim bytesDone As Long = 0
        Dim watch = Stopwatch.StartNew()
        Dim current As Integer = 0
        Dim total = pending.Count + deletes.Count
        Dim synced As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim deletedPaths As New List(Of String)
        Try
            For Each item In pending
                token.ThrowIfCancellationRequested()
                LastFailed = item.Path
                current += 1
                ReportSyncProgress(current, total, item.Path, bytesDone, bytesTotal,
                                   If(watch.ElapsedMilliseconds > 0, bytesDone / watch.Elapsed.TotalSeconds, 0))
                Dim target = SafeTargetPath(plan.InstancePath, item.Path)
                Dim before = bytesDone
                DownloadFile(plan.Source, item.Path, target, item.Sha256, item.Size, token,
                             Sub(delta)
                                 bytesDone = before + delta
                                 ReportSyncProgress(current, total, item.Path, bytesDone, bytesTotal,
                                                    If(watch.ElapsedMilliseconds > 0, bytesDone / watch.Elapsed.TotalSeconds, 0))
                             End Sub)
                If bytesDone < before + item.Size Then bytesDone = before + item.Size
                synced(item.Path) = item.Sha256
            Next
            For Each item In deletes
                token.ThrowIfCancellationRequested()
                current += 1
                Dim target = SafeTargetPath(plan.InstancePath, item.Path)
                If IO.File.Exists(target) Then IO.File.Delete(target)
                deletedPaths.Add(item.Path)
                ReportSyncProgress(current, total, item.Path, bytesDone, bytesTotal,
                                   If(watch.ElapsedMilliseconds > 0, bytesDone / watch.Elapsed.TotalSeconds, 0))
            Next
            SavePlanState(plan, synced, deletedPaths)
            Dim message = $"共处理 {synced.Count + deletedPaths.Count} 个文件，耗时 {Math.Round(watch.Elapsed.TotalSeconds, 1)} 秒"
            AppendHistory(plan, "成功", synced.Count + deletedPaths.Count, bytesDone, message)
            UpdateSourceRuntime(plan.Source, "成功", plan.ReleaseId, True)
            ClearManifestCache()
            ReportSyncProgress(total, total, "", bytesDone, bytesTotal, 0)
            Return synced.Count + deletedPaths.Count
        Catch ex As OperationCanceledException
            AppendHistory(plan, "已取消", synced.Count, bytesDone, "同步任务已取消，可稍后重试并续传")
            UpdateSourceRuntime(plan.Source, "已取消", plan.ReleaseId, False)
            Throw
        Catch ex As Exception
            AppendHistory(plan, "失败", synced.Count, bytesDone, ex.Message)
            UpdateSourceRuntime(plan.Source, "失败", plan.ReleaseId, False)
            Throw
        Finally
            Cancellation = Nothing
            ModIotaUI.IotaSetBusy(False)
        End Try
    End Function

    ''' <summary>启动时自动同步，由 ModLaunch 的加载任务调用。</summary>
    Public Sub SyncBeforeLaunch(Optional Loader As LoaderTask(Of Integer, Integer) = Nothing)
        Dim stage As Action(Of String, Double) =
            Sub(text As String, progress As Double)
                If Loader Is Nothing Then Return
                Try
                    '玩家在启动页点了「取消」时，把同步任务一起停掉，别让下载继续跑
                    If Loader.IsCanceled Then CancelIotaSync()
                    If text <> "" Then Loader.Name = "PCL OS 同步：" & text
                    If progress >= 0 Then Loader.Progress = progress
                Catch ex As Exception
                    Logger.Warn(ex, "更新启动同步阶段失败")
                End Try
            End Sub
        Try
            stage("检查同步源", 0.02)
            Dim sources = LoadSources()
            If sources.Count = 0 Then
                stage("没有配置同步源，跳过", 1)
                Return
            End If
            Dim selectedPath = If(McInstanceSelected Is Nothing, "", If(McInstanceSelected.PathVersion, ""))
            Dim target As JObject = Nothing
            Dim targetIndex As Integer = -1
            For i = 0 To sources.Count - 1
                Dim source = DirectCast(sources(i), JObject)
                Dim path = ""
                Try
                    path = ResolveInstancePath(source)
                Catch ex As Exception
                    Logger.Warn(ex, "解析同步源的实例目录失败")
                End Try
                If path <> "" AndAlso selectedPath <> "" AndAlso
                   String.Equals(path.TrimEnd("\"c), selectedPath.TrimEnd("\"c), StringComparison.OrdinalIgnoreCase) Then
                    target = source
                    targetIndex = i
                    Exit For
                End If
                If target Is Nothing AndAlso McInstanceSelected IsNot Nothing AndAlso
                   String.Equals(If(source("instanceName")?.ToString(), ""), McInstanceSelected.Name,
                                 StringComparison.OrdinalIgnoreCase) Then
                    target = source
                    targetIndex = i
                End If
            Next
            If target Is Nothing Then
                stage("当前版本没有对应的同步源，跳过", 1)
                Return
            End If
            stage("对比服务器文件清单", 0.2)
            Dim plan = BuildSyncPlan(target, targetIndex)
            For Each item In plan.Conflicts
                item.UseServer = False '启动流程不覆盖玩家改动，留给同步页处理
            Next
            If Not plan.HasChange Then
                UpdateSourceRuntime(target, "已是最新", plan.ReleaseId, False)
                stage("已是最新，无需同步", 1)
                Return
            End If
            Dim summary = SyncPlanSummary(plan)
            Dim message = $"服务器 {plan.InstanceName} 有新版本 {plan.ReleaseId}。" & vbCrLf &
                          summary & vbCrLf &
                          $"需要下载 {FormatIotaSize(plan.PendingBytes)}。" & vbCrLf &
                          "玩家自行添加的文件不会被删除。"
            If plan.Conflicts.Count > 0 Then
                message &= vbCrLf & vbCrLf & "检测到本地冲突，本次会保留本地版本，可稍后前往 设置 → 同步 处理。"
            End If
            stage("等待确认是否更新", 0.28)
            If MyMsgBox(message, "PCL OS 同步", "立即更新", "取消启动") <> 1 Then Throw New OperationCanceledException()
            stage("准备同步", 0.3)
            IotaLaunchStage = stage
            Try
                ExecuteSync(plan, False)
            Finally
                IotaLaunchStage = Nothing
            End Try
            stage("同步完成", 1)
        Catch ex As OperationCanceledException
            IotaLaunchStage = Nothing
            '取消后顺手刷新同步页，别让它停在半路的状态
            Try
                RunInUi(Sub() ModIotaUI.IotaRefreshAll())
            Catch
            End Try
            Throw
        Catch ex As Exception
            IotaLaunchStage = Nothing
            Logger.Error(ex, "启动前同步失败")
            If MyMsgBox("启动前同步失败：" & ex.Message & vbCrLf & "是否仍要继续启动？", "同步失败",
                        "继续启动", "取消启动", IsWarn:=True) <> 1 Then
                Throw New OperationCanceledException()
            End If
        End Try
    End Sub


#End Region

#Region "网络请求"

    Public Function CurrentIotaAddress() As String
        Return IotaAddress
    End Function

    Private Function IotaRequest(code As String, endpoint As String, Optional instanceId As Integer? = Nothing) As JObject
        Dim lastError As Exception = Nothing
        For attempt As Integer = 1 To 3
            Try
                Return RequestJson(IotaAddress, code, endpoint, instanceId)
            Catch ex As Exception
                '同步码错误、服务器明确报错这类问题重试也没用，直接抛给调用方
                If Not IsIotaTransportError(ex) Then Throw
                lastError = ex
                Logger.Warn(ex, $"同步请求第 {attempt} 次失败：{endpoint}")
                If attempt < 3 Then Thread.Sleep(If(attempt = 1, 400, 1200))
            End Try
        Next
        Throw New Exception("无法连接同步服务器：" & lastError.Message)
    End Function

    ''' <summary>判断异常是不是网络层问题（连不上、超时、连接被断开），只有这类才值得换节点重试。</summary>
    Private Function IsIotaTransportError(ex As Exception) As Boolean
        Dim current As Exception = ex
        Do While current IsNot Nothing
            If TypeOf current Is WebException OrElse
               TypeOf current Is HttpRequestException OrElse
               TypeOf current Is Sockets.SocketException OrElse
               TypeOf current Is IO.IOException OrElse
               TypeOf current Is Threading.Tasks.TaskCanceledException Then Return True
            current = current.InnerException
        Loop
        Return False
    End Function

    Private Function RequestJson(address As String, code As String, endpoint As String,
                                 Optional instanceId As Integer? = Nothing) As JObject
        Using client As New HttpClient()
            client.Timeout = TimeSpan.FromSeconds(30)
            client.DefaultRequestHeaders.Add("X-Iota-Sync-Code", code)
            Dim url = address.TrimEnd("/"c) & "/api/plugins/mslx-plugin-iota-sync/sync/" & endpoint
            If instanceId.HasValue Then url &= "?instanceId=" & instanceId.Value.ToString(Globalization.CultureInfo.InvariantCulture)
            Dim response = client.GetAsync(url).Result
            Dim body As String = ""
            Try
                body = response.Content.ReadAsStringAsync().Result
            Catch ex As Exception
                Logger.Warn(ex, "读取同步服务器响应失败")
            End Try
            If body Is Nothing Then body = ""
            If Not response.IsSuccessStatusCode Then
                '只看响应里是否明确写着 Unauthorized，不再单凭状态码 401 判定
                Dim reason As String = If(response.ReasonPhrase, "")
                Dim isUnauthorized As Boolean = reason.IndexOf("unauthorized", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                                                body.IndexOf("unauthorized", StringComparison.OrdinalIgnoreCase) >= 0
                If isUnauthorized Then
                    Throw New Exception("同步码错误或已失效，请向服主确认后重试。")
                End If
                Dim detail As String = ""
                Try
                    Dim json = JObject.Parse(body)
                    detail = If(json("message")?.ToString(), If(json("error")?.ToString(), ""))
                Catch ex As Exception
                    '不是 JSON，就直接用原文
                End Try
                If detail = "" Then detail = body.Trim()
                If detail.Length > 200 Then detail = detail.Substring(0, 200) & "…"
                Throw New Exception($"服务器返回 {CInt(response.StatusCode)}" &
                                    If(detail = "", If(reason = "", "。", $"（{reason}）。"), $"：{detail}"))
            End If
            Return JObject.Parse(body)
        End Using
    End Function

    Public Function TestSourceConnection(source As JObject) As IotaTestResult
        Dim result As New IotaTestResult()
        Try
            If source Is Nothing Then Throw New Exception("同步源不存在")
            If source("code") Is Nothing Then Throw New Exception("同步源缺少同步码")
            Dim instanceId As Integer? = Nothing
            If source("instanceId") IsNot Nothing Then instanceId = CInt(source("instanceId"))
            Dim watch = Stopwatch.StartNew()
            Dim info = IotaRequest(source("code").ToString(), "source")
            If info("instanceName") IsNot Nothing Then result.InstanceName = info("instanceName").ToString()
            Dim manifest = IotaRequest(source("code").ToString(), "manifest", instanceId)
            If manifest("instanceName") IsNot Nothing Then result.InstanceName = manifest("instanceName").ToString()
            watch.Stop()
            result.Ok = True
            result.Latency = CInt(watch.ElapsedMilliseconds)
            result.Address = CurrentIotaAddress()
            result.Message = "同步码、实例与 manifest 清单均可正常访问"
        Catch ex As Exception
            result.Ok = False
            result.Message = ex.Message
        End Try
        Return result
    End Function

    Private Sub DownloadFile(source As JObject, relative As String, target As String, expected As String,
                             expectedSize As Long, token As CancellationToken, onProgress As Action(Of Long))
        IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(target))
        Dim temp = target & ".iota-downloading"
        Dim lastError As Exception = Nothing
        For attempt = 1 To 3
            token.ThrowIfCancellationRequested()
            Dim reported As Long = 0
            Try
                Dim offset As Long = 0
                If IO.File.Exists(temp) Then
                    Try
                        offset = New IO.FileInfo(temp).Length
                        If offset > 0 AndAlso expectedSize > 0 AndAlso offset = expectedSize AndAlso Sha256(temp) = expected Then
                            ReplaceFile(temp, target)
                            onProgress(offset)
                            Return
                        End If
                    Catch ex As Exception
                        '临时文件被占用或读不了，当作没有断点，换临时文件名重下
                        Logger.Warn(ex, $"读取残留临时文件失败：{relative}")
                        offset = -1
                    End Try
                    If offset >= 0 AndAlso expectedSize > 0 AndAlso offset > expectedSize Then
                        Try
                            IO.File.Delete(temp)
                        Catch ex As Exception
                            Logger.Warn(ex, $"清理过大的临时文件失败：{relative}")
                        End Try
                        offset = 0
                    End If
                End If
                '打开本地临时文件；被别的进程（残留的下载线程、杀毒软件）占着就换个临时文件名，别把整次同步拖挂
                Dim tempFile As String = temp
                Dim output As IO.FileStream = Nothing
                If offset > 0 Then
                    output = TryOpenTemp(tempFile, False) '续传，追加写
                    If output Is Nothing Then offset = 0 '被占用时打不开，退回从头下
                End If
                If output Is Nothing Then
                    If offset < 0 Then offset = 0
                    output = TryOpenTemp(tempFile, True) '覆盖写，避免旧残片混进新文件
                End If
                If output Is Nothing Then
                    tempFile = target & ".iota-downloading-" & RandomInteger(100000, 999999)
                    offset = 0
                    output = TryOpenTemp(tempFile, True)
                End If
                If output Is Nothing Then
                    Throw New Exception("本地临时文件被其他程序占用，请关闭其他正在同步的窗口或安全软件后重试")
                End If
                Using output
                    Using client As New HttpClient()
                        client.Timeout = TimeSpan.FromMinutes(10)
                        client.DefaultRequestHeaders.Add("X-Iota-Sync-Code", source("code").ToString())
                        Dim url = CurrentIotaAddress().TrimEnd("/"c) &
                                  "/api/plugins/mslx-plugin-iota-sync/sync/files/" &
                                  String.Join("/", relative.Split("/"c).Select(Function(x) Uri.EscapeDataString(x)))
                        url &= "?instanceId=" & CInt(source("instanceId")).ToString(Globalization.CultureInfo.InvariantCulture)
                        Dim request As New HttpRequestMessage(HttpMethod.Get, url)
                        If offset > 0 Then request.Headers.Range = New System.Net.Http.Headers.RangeHeaderValue(offset, Nothing)
                        Using response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).Result
                            If offset > 0 AndAlso response.StatusCode <> HttpStatusCode.PartialContent Then
                                '服务端不支持续传，重头写
                                output.SetLength(0)
                                output.Position = 0
                                reported = 0
                                offset = 0
                            End If
                            response.EnsureSuccessStatusCode()
                            Using input = response.Content.ReadAsStreamAsync().Result
                                Dim buffer(65535) As Byte
                                Do
                                    token.ThrowIfCancellationRequested()
                                    Dim read = input.Read(buffer, 0, buffer.Length)
                                    If read <= 0 Then Exit Do
                                    output.Write(buffer, 0, read)
                                    reported += read
                                    onProgress(reported)
                                Loop
                            End Using
                        End Using
                    End Using
                End Using
                token.ThrowIfCancellationRequested() '取消后不要再算哈希、不要再落盘
                If Sha256(tempFile) <> expected Then
                    Try
                        IO.File.Delete(tempFile)
                    Catch ex As Exception
                        Logger.Warn(ex, $"校验失败后删除临时文件失败：{relative}")
                    End Try
                    Throw New Exception("文件校验失败")
                End If
                ReplaceFile(tempFile, target)
                '顺手清掉这个名字可能残留的其它临时分片
                Try
                    For Each leftover In IO.Directory.GetFiles(IO.Path.GetDirectoryName(target),
                                                               IO.Path.GetFileName(target) & ".iota-downloading-*")
                        Try
                            IO.File.Delete(leftover)
                        Catch
                        End Try
                    Next
                Catch
                End Try
                Return
            Catch ex As OperationCanceledException
                Throw
            Catch ex As Exception
                lastError = ex
                Logger.Warn(ex, $"下载 {relative} 第 {attempt} 次失败")
                If attempt < 3 Then Thread.Sleep(1200)
            End Try
        Next
        Throw New Exception($"下载失败（已重试 3 次）：{relative}：{If(lastError Is Nothing, "", lastError.Message)}")
    End Sub

    ''' <summary>以独占写入方式打开临时文件，被占用时返回 Nothing。Recreate 为 True 时清空重写。</summary>
    Private Function TryOpenTemp(path As String, Recreate As Boolean) As IO.FileStream
        Try
            Dim mode As IO.FileMode = If(Recreate, IO.FileMode.Create, IO.FileMode.Append)
            Return New IO.FileStream(path, mode, IO.FileAccess.Write, IO.FileShare.None)
        Catch ex As Exception
            Logger.Warn(ex, $"临时文件被占用：{IO.Path.GetFileName(path)}")
            Return Nothing
        End Try
    End Function

    Private Sub ReplaceFile(temp As String, target As String)
        For i = 1 To 5
            Try
                If IO.File.Exists(target) Then IO.File.Delete(target)
                IO.File.Move(temp, target)
                Return
            Catch ex As IO.IOException When i < 5
                '游戏或杀毒软件可能正占用目标文件，稍等再试
                Logger.Warn(ex, $"替换文件失败，第 {i} 次重试：{IO.Path.GetFileName(target)}")
                Thread.Sleep(200)
            End Try
        Next
    End Sub

#End Region

#Region "诊断"

    Public Function BuildDiagnosticReport(source As JObject, Optional plan As IotaSyncPlan = Nothing) As String
        Dim builder As New StringBuilder()
        builder.AppendLine("PCL OS 同步诊断报告")
        builder.AppendLine("生成时间：" & Date.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"))
        builder.AppendLine("启动器版本：" & IotaLauncherVersion)
        builder.AppendLine("系统：" & Environment.OSVersion.ToString())
        builder.AppendLine("运行库：" & Environment.Version.ToString())
        builder.AppendLine()
        If source Is Nothing Then
            builder.AppendLine("同步源：未选择")
            Return builder.ToString()
        End If
        builder.AppendLine("同步源：" & If(source("instanceName")?.ToString(), ""))
        builder.AppendLine("服务器：" & CurrentIotaAddress() & "（内置地址，不写入配置）")
        builder.AppendLine("实例：" & If(source("instanceId")?.ToString(), ""))
        builder.AppendLine("绑定目录：" & ResolveInstancePath(source))
        Dim code = If(source("code")?.ToString(), "")
        builder.AppendLine("同步码：" & New String("*"c, Math.Min(code.Length, 8)) & "（已脱敏，长度 " & code.Length & "）")
        builder.AppendLine()
        builder.AppendLine("连接检查：")
        Dim test = TestSourceConnection(source)
        builder.AppendLine(If(test.Ok, $"通过，{test.Latency} ms，{test.Message}", "失败：" & test.Message))
        builder.AppendLine()
        builder.AppendLine("当前差异：")
        Try
            If plan Is Nothing Then plan = BuildSyncPlan(source)
            builder.AppendLine(SyncPlanSummary(plan))
            For Each item In plan.Items.Take(80)
                builder.AppendLine($"  [{item.Kind}] {item.Path}  {item.Reason}")
            Next
        Catch ex As Exception
            builder.AppendLine("差异扫描失败：" & ex.Message)
        End Try
        builder.AppendLine()
        builder.AppendLine("最近同步历史：")
        Dim history = LoadIotaHistory()
        For Each entry In history.OfType(Of JObject)().Reverse().Take(5)
            builder.AppendLine($"  {entry("time")} | {entry("result")} | {entry("fileCount")} 个文件 | " &
                               $"{FormatIotaSize(If(entry("bytes") Is Nothing, 0L, CLng(entry("bytes"))))} | {entry("message")}")
        Next
        Return builder.ToString()
    End Function

    Public Function FormatIotaSize(bytes As Long) As String
        If bytes < 1024 Then Return bytes & " B"
        If bytes < 1024 * 1024 Then Return Math.Round(bytes / 1024, 1) & " KB"
        If bytes < 1024L * 1024 * 1024 Then Return Math.Round(bytes / 1024 / 1024, 1) & " MB"
        Return Math.Round(bytes / 1024 / 1024 / 1024, 2) & " GB"
    End Function

#End Region

#Region "文件工具"

    ''' <summary>把清单中的相对路径安全地转换为实例内的绝对路径，禁止路径穿越。</summary>
    Public Function SafeTargetPath(root As String, relative As String) As String
        If String.IsNullOrWhiteSpace(relative) Then Throw New Exception("清单包含非法路径：" & relative)
        Dim rel = relative.Replace("/"c, "\"c)
        If rel.Contains(":") OrElse rel.StartsWith("\"c) Then Throw New Exception("清单包含非法路径：" & relative)
        Dim parts = rel.Split("\"c)
        If parts.Any(Function(p) p = "" OrElse p = "." OrElse p = "..") Then Throw New Exception("清单包含非法路径：" & relative)
        Dim rootFull = IO.Path.GetFullPath(root).TrimEnd("\"c) & "\"
        Dim targetFull = IO.Path.GetFullPath(IO.Path.Combine(rootFull, rel))
        If Not targetFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) Then
            Throw New Exception("清单包含非法路径：" & relative)
        End If
        Return targetFull
    End Function

    Private Function FileMatches(file As String, expected As String) As Boolean
        Return IO.File.Exists(file) AndAlso String.Equals(Sha256(file), expected, StringComparison.OrdinalIgnoreCase)
    End Function

    Public Function Sha256(file As String) As String
        Using stream = IO.File.OpenRead(file)
            Using sha = System.Security.Cryptography.SHA256.Create()
                Return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant()
            End Using
        End Using
    End Function

#End Region

End Module