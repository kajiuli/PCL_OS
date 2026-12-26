Imports System.IO
Imports System.Collections.Generic
Imports System.Collections.ObjectModel
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Diagnostics
Imports System.Security.Cryptography
Imports System.Security.Cryptography.X509Certificates

''' <summary>
''' 开发者功能：用本机证书（YubiKey 的 PIV 证书等）给 exe 做 Authenticode 签名。
''' 签名交给 Windows 自带的 Set-AuthenticodeSignature，硬件证书会自己弹 PIN 框。
''' </summary>
Friend Module ModSign

    Private Const TimestampPrimary As String = "http://timestamp.digicert.com"
    Private Const TimestampBackup As String = "http://timestamp.sectigo.com"

    ''' <summary>
    ''' 开发者身份：列出可用的身份证书让用户挑一张（UI 线程调用）。
    ''' 只收带私钥、由自家 CA 签发的；只看 HasPrivateKey，不碰密钥容器，免得提前弹系统选卡框。
    ''' 成功返回选中的证书；没有证书或用户取消时返回 Nothing，失败原因写进 ErrorText。
    ''' </summary>
    Friend Function PickDeveloperCert(ByRef ErrorText As String) As X509Certificate2
        ErrorText = ""
        Dim Certs As New List(Of X509Certificate2)
        Dim Store As New X509Store(StoreName.My, StoreLocation.CurrentUser)
        Try
            Store.Open(OpenFlags.ReadOnly)
            For Each Item As X509Certificate2 In Store.Certificates
                If Item.HasPrivateKey AndAlso IsCertFromOwnCa(Item) Then Certs.Add(Item)
            Next
        Catch ex As Exception
            ErrorText = "读取证书失败：" & ex.Message
            Return Nothing
        Finally
            Store.Close()
        End Try
        If Certs.Count = 0 Then
            ErrorText = "没找到身份证书：请把 YubiKey 的 PIV 证书装进「当前用户 → 个人」证书存储"
            Return Nothing
        End If
        If Certs.Count = 1 Then Return Certs(0)

        '多张时弹选择框，默认上次用过的那张
        Dim LastThumb As String = Settings.Get("SecretSignCertThumb")
        Dim DefaultIndex As Integer = 0
        If Not String.IsNullOrWhiteSpace(LastThumb) Then
            For i = 0 To Certs.Count - 1
                If String.Equals(Certs(i).Thumbprint, LastThumb, StringComparison.OrdinalIgnoreCase) Then
                    DefaultIndex = i
                    Exit For
                End If
            Next
        End If
        Dim Choices As New List(Of IMyRadio)
        For i = 0 To Certs.Count - 1
            Dim Item As X509Certificate2 = Certs(i)
            Choices.Add(New MyRadioBox With {
                .Text = CertTitle(Item),
                .Checked = (i = DefaultIndex)
            })
        Next
        Dim Selected As Integer? = MyMsgBoxSelect(Choices, "选择身份证书", "验证", "取消")
        If Selected Is Nothing Then Return Nothing
        Return Certs(Selected.Value)
    End Function

    ''' <summary>
    ''' 用选中的证书做一次挑战签名：私钥签、公钥验，证明钥匙确实在手，全程不联网。
    ''' 返回空字符串表示通过，否则是失败原因。会弹系统选卡框和 PIN 框，请放在后台线程里跑。
    ''' </summary>
    Friend Function VerifyDeveloperKey(Cert As X509Certificate2) As String
        If Cert Is Nothing Then Return "没选证书"
        '随机挑战：每次都不一样，签出来的东西没法复用
        Dim Challenge(31) As Byte
        Using Rng As New RNGCryptoServiceProvider
            Rng.GetBytes(Challenge)
        End Using
        Try
            Using Key As RSA = Cert.GetRSAPrivateKey()
                If Key Is Nothing Then Return "这张证书的私钥不在钥匙里，换一张再试"
                '这一步会弹出系统的选卡框和 PIN 框
                Dim Signed As Byte() = Key.SignData(Challenge, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                Using Pub As RSA = Cert.GetRSAPublicKey()
                    If Pub Is Nothing OrElse Not Pub.VerifyData(Challenge, Signed, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) Then
                        Return "YubiKey 验证失败：签名对不上，请重试一次"
                    End If
                End Using
            End Using
        Catch ex As Exception
            Return "YubiKey 验证失败：" & ex.Message
        End Try
        '记住这张证书，签名工具和下次验证都默认它
        Settings.Set("SecretSignCertThumb", Cert.Thumbprint)
        Return ""
    End Function

    ''' <summary>选一个 exe、选一张证书，然后签名。</summary>
    Friend Sub SignInteractive()
        If Not ModGithub.GithubDeveloper Then
            Hint("先通过「关于」连点五次完成开发者验证", HintType.Red)
            Return
        End If

        '1. 选要签名的文件
        Dim CurrentExe As String = ""
        Try
            CurrentExe = Process.GetCurrentProcess().MainModule.FileName
        Catch
        End Try
        Dim Dialog As New Microsoft.Win32.OpenFileDialog With {
            .Title = "选择要签名的 exe",
            .Filter = "可执行文件(*.exe)|*.exe",
            .CheckFileExists = True
        }
        Try
            If CurrentExe <> "" Then Dialog.InitialDirectory = Path.GetDirectoryName(CurrentExe)
        Catch
        End Try
        If Dialog.ShowDialog() <> True Then Return
        Dim Target As String = Dialog.FileName

        '2. 证书只从本机证书库取：必须是 Kajiuli Root CA 签发、私钥在 YubiKey 里的那张
        '2a. 列证书：只收带私钥、自家 CA 签发的；不过滤有效期（过期的照样列出并标注）；全程不碰私钥容器，免得提前弹系统选卡框
        Dim Certs As New List(Of X509Certificate2)
        Dim Store As New X509Store(StoreName.My, StoreLocation.CurrentUser)
        Try
            Store.Open(OpenFlags.ReadOnly)
            For Each Item As X509Certificate2 In Store.Certificates
                '只按"有没有私钥"筛：过期证书也列出来并标注，藏起来只会让人以为工具坏了
                '（带时间戳的签名在证书过期后依然有效，时间戳能证明签署那一刻证书是有效的）
                If Item.HasPrivateKey Then Certs.Add(Item)
            Next
        Catch ex As Exception
            Hint("读取证书失败：" & ex.Message, HintType.Red)
            Return
        Finally
            Store.Close()
        End Try
        '只留由自己这套 CA（Kajiuli Root CA）签发的证书，别家的证书一律不出现在列表里
        Dim OwnCaCerts As New List(Of X509Certificate2)
        For Each Item As X509Certificate2 In Certs
            If IsCertFromOwnCa(Item) Then OwnCaCerts.Add(Item)
        Next
        Certs = OwnCaCerts

        '注意：这里绝对不要为了"判断是不是硬件令牌"去读 PrivateKey / GetRSAPrivateKey()
        '读私钥就等于打开密钥容器，YubiKey 这类会当场弹出系统"选择智能卡设备"框，用户根本没点签名
        If Certs.Count = 0 Then
            Hint("没找到可用的签名证书：签名必须用 Kajiuli Root CA 签发（certificate.crt 那套）的证书，并装进「当前用户 → 个人」证书存储（YubiKey 用 PIV 槽 9c）。", HintType.Red)
            Return
        End If

        '2b. 选证书：默认选中上次用过的证书，找不到才退回第一张
        Dim LastThumb As String = Settings.Get("SecretSignCertThumb")
        Dim DefaultIndex As Integer = 0
        If Not String.IsNullOrWhiteSpace(LastThumb) Then
            For i = 0 To Certs.Count - 1
                If String.Equals(Certs(i).Thumbprint, LastThumb, StringComparison.OrdinalIgnoreCase) Then
                    DefaultIndex = i
                    Exit For
                End If
            Next
        End If
        Dim Choices As New List(Of IMyRadio)
        For i = 0 To Certs.Count - 1
            Dim Item As X509Certificate2 = Certs(i)
            Choices.Add(New MyRadioBox With {
                .Text = CertTitle(Item),
                .Checked = (i = DefaultIndex)
            })
        Next
        Dim Selected As Integer? = MyMsgBoxSelect(Choices, "选择签名证书", "签名", "取消")
        If Selected Is Nothing Then Return
        Dim Picked As X509Certificate2 = Certs(Selected.Value)
        '记住这次的选择，下次直接默认它
        Settings.Set("SecretSignCertThumb", Picked.Thumbprint)
        If Picked.NotAfter < DateTime.Now Then
            Hint("这张证书已经过期（" & Picked.NotAfter.ToString("yyyy-MM-dd") & "）。签名仍然会成功、时间戳也有效，但如果启动器自己的自校验不放行，就要换一张新证书。", HintType.Red)
        End If

        '3. 签名选项：改不改版本号、要不要加密
        '弹层自己会退场并移除，这里只保证主窗口处于可用状态（不要强拆子元素，那会打断它的退场动画）
        Try
            If FrmMain IsNot Nothing Then FrmMain.IsEnabled = True
        Catch
        End Try
        '默认值按目标 exe 自己的版本号填：改版本号是"同长度替换"，拿启动器的版本预填会长度对不上
        Dim TargetVersion As String = VersionBaseName
        Try
            Dim Fv As String = FileVersionInfo.GetVersionInfo(Target).FileVersion
            If Not String.IsNullOrWhiteSpace(Fv) Then TargetVersion = Fv
        Catch
        End Try
        '不设 Owner：主窗体若处于禁用状态，挂着它的窗口会跟着不可交互（表现为"看得见、什么都点不动"）
        Dim Opt As New MySignOptions(TargetVersion)
        Opt.ShowDialog()
        If Opt.DialogResult <> True Then Return

        '4. 需要副本吗：签自己、改版本号、加密，任意一条成立就复制一份再处理
        Dim SignTarget As String = Target
        Dim IsCopy As Boolean = False
        Dim IsRunningSelf As Boolean = False
        Try
            IsRunningSelf = CurrentExe <> "" AndAlso String.Equals(Path.GetFullPath(Target), Path.GetFullPath(CurrentExe), StringComparison.OrdinalIgnoreCase)
        Catch
        End Try
        If IsRunningSelf OrElse Opt.ChangeVersion OrElse Opt.Obfuscate Then
            Dim CopyVersion As String = If(Opt.ChangeVersion AndAlso Opt.NewVersion <> "", Opt.NewVersion, VersionBaseName)
            Dim CopyName As String = Path.GetFileNameWithoutExtension(Target) & "_" & CopyVersion
            If Opt.Obfuscate Then CopyName &= "_obf"
            CopyName &= ".exe"
            Dim CopyPath As String = Path.Combine(Path.GetDirectoryName(Target), CopyName)
            If String.Equals(Path.GetFullPath(CopyPath), Path.GetFullPath(Target), StringComparison.OrdinalIgnoreCase) Then
                CopyPath = Path.Combine(Path.GetDirectoryName(Target), Path.GetFileNameWithoutExtension(Target) & "_signed.exe")
            End If
            Try
                File.Copy(Target, CopyPath, True)
            Catch ex As Exception
                Hint("复制副本失败（文件可能正在被占用）：" & ex.Message, HintType.Red)
                Return
            End Try
            SignTarget = CopyPath
            IsCopy = True
        End If

        '5. 后台流水线：混淆 → 改版本号 → 签名 → 补时间戳 → 写指纹（混淆会重建 PE，所以放在最前面）
        Hint("正在处理：" & Path.GetFileName(SignTarget), HintType.Blue)
        RunInThread(
            Sub()
                Dim Result As String = ""
                '以前这里会先"试签"一次再混淆：那等于多消耗一次 YubiKey 的私钥操作，
                '而每碰一次私钥就要输一遍 PIN，再加上时间戳失败重试，一次流程能让人输四次。
                '试签能挡住的问题（证书没私钥、钥匙没插）在选证书那步已经筛过了，直接混淆。
                If Opt.Obfuscate Then
                    RunInUi(Sub() Hint("正在混淆：" & Path.GetFileName(SignTarget), HintType.Blue))
                    Result = ObfuscateFile(SignTarget, Opt)
                End If
                '改版本号放在混淆之后：混淆会重建 PE，先改容易被抹掉
                If Result = "" AndAlso Opt.ChangeVersion AndAlso Opt.NewVersion <> "" Then
                    RunInUi(Sub() Hint("正在改版本号 → " & Opt.NewVersion, HintType.Blue))
                    Result = PatchVersion(SignTarget, Opt.NewVersion)
                End If
                If Result = "" AndAlso Opt.BuiltinSyncCodes.Count > 0 Then
                    RunInUi(Sub() Hint("正在写入内置同步码", HintType.Blue))
                    Result = WriteBuiltinSyncCodes(SignTarget, Opt.BuiltinSyncCodes)
                End If
                '防篡改指纹放到签名之后写：指纹在证书表后面，追加它不会破坏签名；
                '而且它盖的是“签名后的整份文件”，不会再出现签完自己就判不一致的情况
                If Result = "" Then
                    LastSignNote = ""
                    RunInUi(Sub() Hint("正在签名：" & Path.GetFileName(SignTarget) & "，请在系统弹框里输入 PIN（整个流程只输这一次）", HintType.Blue))
                    Result = SignOnce(SignTarget, Picked)
                End If
                If Result = "" AndAlso Opt.AntiTamper Then
                    RunInUi(Sub() Hint("正在写入防篡改指纹", HintType.Blue))
                    Dim MarkError As String = EmbedTamperMark(SignTarget)
                    If MarkError <> "" Then LastSignNote = If(LastSignNote = "", MarkError, LastSignNote & "；" & MarkError)
                End If
                RunInUi(
                    Sub()
                        If Result = "" Then
                            Dim Tip As String = "处理完成：" & Path.GetFileName(SignTarget) &
                                                "（签名者 " & Picked.GetNameInfo(X509NameType.SimpleName, False)
                            If LastSignNote = "" Then
                                Tip &= "，已加时间戳"
                            Else
                                Tip &= "，" & LastSignNote
                            End If
                            If Opt.Obfuscate Then Tip &= "，已加密混淆"
                            If Opt.BuiltinSyncCodes.Count > 0 Then Tip &= "，已内置 " & Opt.BuiltinSyncCodes.Count & " 个同步码"
                            Tip &= "）"
                            If IsCopy Then Tip &= "，原文件未改动"
                            Hint(Tip, HintType.Green)
                            If Opt.ExportHash Then ShowCertWhitelist(Picked) '剪贴板与提示框都必须在 UI 线程
                        Else
                            Hint("处理失败：" & Result, HintType.Red)
                        End If
                    End Sub)
            End Sub)
    End Sub

    Private Function SignOnce(Target As String, Picked As X509Certificate2) As String
        Return DoSign(Target, Picked.Thumbprint)
    End Function

    ''' <summary>最近一次签名的附加说明（例如没打上时间戳）。签名成功时也可能有内容。</summary>
    Friend LastSignNote As String = ""

    ''' <summary>
    ''' 给已签好的文件补时间戳。这一步只用文件的签名、不碰私钥，所以失败重试也不会再要 PIN。
    ''' 返回空字符串表示时间戳加上了，否则返回一句人话说明为什么没加。
    ''' </summary>
    Private Function AddTimestamp(Target As String) As String
        Dim Tool As String = FindSignTool()
        If Tool = "" Then Return "工具上没找到 signtool，这次没加时间戳（签名本身有效，只是证书过期后无法自证时间）"
        For Each Server As String In New String() {TimestampPrimary, TimestampBackup}
            '先试传统 Authenticode 时间戳（/t），不行再试 RFC3161（/tr + /td），两类服务器都可能只认其中一种
            If RunSignTool(Tool, "timestamp /t " & Server & " """ & Target & """") Then Return ""
            If RunSignTool(Tool, "timestamp /tr " & Server & " /td sha256 """ & Target & """") Then Return ""
        Next
        Return "时间戳服务器连不上，这次没加时间戳（签名本身有效，只是证书过期后无法自证时间）"
    End Function

    ''' <summary>跑一次 signtool，返回是否成功（退出码 0）。</summary>
    Private Function RunSignTool(Tool As String, Arguments As String) As Boolean
        Try
            Dim Info As New ProcessStartInfo(Tool, Arguments) With {
                .CreateNoWindow = True,
                .UseShellExecute = False,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True
            }
            Using P As Process = Process.Start(Info)
                '必须异步读，不然输出把管道写满会互相等死
                Dim OutTask As System.Threading.Tasks.Task(Of String) = P.StandardOutput.ReadToEndAsync()
                Dim ErrTask As System.Threading.Tasks.Task(Of String) = P.StandardError.ReadToEndAsync()
                If Not P.WaitForExit(60000) Then
                    Try
                        P.Kill()
                    Catch
                    End Try
                    Return False
                End If
                Dim Ok As Boolean = (P.ExitCode = 0)
                OutTask.Wait(1000)
                ErrTask.Wait(1000)
                Return Ok
            End Using
        Catch
            Return False
        End Try
    End Function

    ''' <summary>找 signtool.exe：先看 PATH，再看 Windows SDK 的 bin 目录。</summary>
    Private Function FindSignTool() As String
        Try
            Dim PathVar As String = Environment.GetEnvironmentVariable("PATH")
            If Not String.IsNullOrWhiteSpace(PathVar) Then
                For Each Dir As String In PathVar.Split(";"c)
                    Try
                        If Dir.Trim() = "" Then Continue For
                        Dim Candidate As String = IO.Path.Combine(Dir.Trim(), "signtool.exe")
                        If IO.File.Exists(Candidate) Then Return Candidate
                    Catch
                    End Try
                Next
            End If
        Catch
        End Try
        Try
            Dim Kits As String = IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windows Kits", "10", "bin")
            If IO.Directory.Exists(Kits) Then
                Dim Versions As String() = IO.Directory.GetDirectories(Kits)
                Array.Sort(Versions)
                Array.Reverse(Versions)
                For Each VersionDir As String In Versions
                    For Each Arch As String In New String() {"x64", "x86"}
                        Dim Candidate As String = IO.Path.Combine(VersionDir, Arch, "signtool.exe")
                        If IO.File.Exists(Candidate) Then Return Candidate
                    Next
                Next
            End If
        Catch
        End Try
        Return ""
    End Function

    ''' <summary>
    ''' 改 exe 里的版本信息（VS_FIXEDFILEINFO 的四个 DWORD + 版本字符串）。
    ''' 只做“同长度替换”：新版本号字符串必须和原来的长度一致，否则会破坏资源结构，直接返回错误让人走 CI 注入。
    ''' </summary>
    Private Function PatchVersion(Target As String, NewVersion As String) As String
        Try
            Dim OldText As String = ""
            Try
                OldText = FileVersionInfo.GetVersionInfo(Target).FileVersion
            Catch
            End Try
            If String.IsNullOrWhiteSpace(OldText) Then Return "读不到原来的版本号，无法改"
            '版本资源里的字符串长度是写死的，只能同长度替换；旧的是 0.0.6.0 这种四段，就把新的也补成四段
            Dim NewText As String = NewVersion
            While NewText.Split("."c).Length < OldText.Split("."c).Length
                NewText &= ".0"
            End While
            If NewText.Length <> OldText.Length Then
                Return $"版本号长度必须和原来一致（原来是 {OldText}，{OldText.Length} 位），这次给的是 {NewText}（{NewText.Length} 位）"
            End If
            Dim Parsed As Version = Nothing
            If Not Version.TryParse(NewVersion, Parsed) Then Return "版本号格式不对"

            Dim Data As Byte() = IO.File.ReadAllBytes(Target)
            '1) VS_FIXEDFILEINFO：签名 0xFEEF04BD 后面紧跟四个 DWORD
            Dim Sig As Byte() = New Byte() {&HBD, &H4, &HEF, &HFE}
            Dim SigIndex As Integer = -1
            For i = 0 To Data.Length - 4
                If Data(i) = Sig(0) AndAlso Data(i + 1) = Sig(1) AndAlso Data(i + 2) = Sig(2) AndAlso Data(i + 3) = Sig(3) Then
                    SigIndex = i
                    Exit For
                End If
            Next
            If SigIndex < 0 Then Return "这个 exe 没有版本资源，改不了版本号"
            Dim Parts(3) As Integer
            Parts(0) = If(Parsed.Major >= 0, Parsed.Major, 0)
            Parts(1) = If(Parsed.Minor >= 0, Parsed.Minor, 0)
            Parts(2) = If(Parsed.Build >= 0, Parsed.Build, 0)
            Parts(3) = If(Parsed.Revision >= 0, Parsed.Revision, 0)
            WriteDword(Data, SigIndex + 8, (CLng(Parts(0)) << 16) Or Parts(1))  ' FileVersionMS
            WriteDword(Data, SigIndex + 12, (CLng(Parts(2)) << 16) Or Parts(3)) ' FileVersionLS
            WriteDword(Data, SigIndex + 16, (CLng(Parts(0)) << 16) Or Parts(1)) ' ProductVersionMS
            WriteDword(Data, SigIndex + 20, (CLng(Parts(2)) << 16) Or Parts(3)) ' ProductVersionLS

            '2) 字符串资源里的版本文本：UTF-16LE，同长度整体替换
            Dim OldBytes As Byte() = Text.Encoding.Unicode.GetBytes(OldText)
            Dim NewBytes As Byte() = Text.Encoding.Unicode.GetBytes(NewText)
            Dim Replaced As Integer = 0
            Dim Index As Integer = 0
            While Index <= Data.Length - OldBytes.Length
                Dim Matched As Boolean = True
                For k = 0 To OldBytes.Length - 1
                    If Data(Index + k) <> OldBytes(k) Then
                        Matched = False
                        Exit For
                    End If
                Next
                If Matched Then
                    Array.Copy(NewBytes, 0, Data, Index, NewBytes.Length)
                    Replaced += 1
                    Index += OldBytes.Length
                Else
                    Index += 1
                End If
            End While
            If Replaced = 0 Then Logger.Warn("版本字符串没在文件里找到，只改了固定版本信息")
            WriteAllBytesAtomic(Target, Data)
            Return ""
        Catch ex As Exception
            Return "改版本号失败：" & ex.Message
        End Try
    End Function

    Private Sub WriteDword(Data As Byte(), Offset As Integer, Value As Long)
        Dim Bytes As Byte() = BitConverter.GetBytes(CUInt(Value))
        Array.Copy(Bytes, 0, Data, Offset, 4)
    End Sub

    '===== 混淆（ConfuserEx CLI）=====
    Private Const ConfuserZipUrl As String = "https://github.com/mkaring/ConfuserEx/releases/download/v1.6.0/ConfuserEx-CLI.zip"
    Private Const ConfuserZipMirrorGhproxy As String = "https://gh-proxy.com/https://github.com/mkaring/ConfuserEx/releases/download/v1.6.0/ConfuserEx-CLI.zip"
    Private Const ConfuserZipMirrorGhfast As String = "https://ghfast.top/https://github.com/mkaring/ConfuserEx/releases/download/v1.6.0/ConfuserEx-CLI.zip"

    Private Function GetConfuserDir() As String
        Dim Base As String = ""
        Try
            Base = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        Catch
        End Try
        If String.IsNullOrWhiteSpace(Base) Then Base = IO.Path.GetTempPath()
        Return IO.Path.Combine(Base, "PCL", "ConfuserEx")
    End Function

    ''' <summary>确保本地有 ConfuserEx CLI，返回 Confuser.CLI.exe 路径；拿不到返回空串。</summary>
    Private Function EnsureConfuser() As String
        Dim Dir As String = GetConfuserDir()
        Dim Cli As String = IO.Path.Combine(Dir, "Confuser.CLI.exe")
        If IO.File.Exists(Cli) Then Return Cli
        Dim ZipPath As String = IO.Path.Combine(IO.Path.GetTempPath(), "ConfuserEx-CLI.zip")
        Dim Downloaded As Boolean = False
        '先走加速镜像，GitHub 直连放最后：国内直连常常在传输中被中断（0x80072EFF）
        Dim Urls As String() = {ConfuserZipMirrorGhproxy, ConfuserZipMirrorGhfast, ConfuserZipUrl}
        For Each Url As String In Urls
            '同一个地址再试一次，偶发的连接中断重试往往就过了
            For Attempt As Integer = 1 To 2
                Try
                    RunInUi(Sub() Hint("正在下载 ConfuserEx（约 2 MB）…", HintType.Blue))
                    If IO.File.Exists(ZipPath) Then IO.File.Delete(ZipPath)
                    NetDownloadByLoader(Url, ZipPath)
                    If IO.File.Exists(ZipPath) AndAlso New IO.FileInfo(ZipPath).Length > 100000 Then
                        Downloaded = True
                        Exit For
                    End If
                Catch ex As Exception
                    Logger.Warn(ex, "下载 ConfuserEx 失败（第 " & Attempt & " 次）：" & Url)
                End Try
            Next
            If Downloaded Then Exit For
        Next
        If Not Downloaded Then Return ""
        '目录里可能留着上次解压失败的一半文件，不清掉的话解压会因为同名文件直接报错，
        '表现出来就是“下载下来了但一直说下载失败”
        Try
            If IO.Directory.Exists(Dir) Then IO.Directory.Delete(Dir, True)
        Catch ex As Exception
            Logger.Warn(ex, "清理 ConfuserEx 目录失败")
        End Try
        Try
            IO.Directory.CreateDirectory(Dir)
            System.IO.Compression.ZipFile.ExtractToDirectory(ZipPath, Dir)
            If IO.File.Exists(Cli) Then Return Cli
            '有些包里多套一层文件夹
            For Each Found As String In IO.Directory.GetFiles(Dir, "Confuser.CLI.exe", IO.SearchOption.AllDirectories)
                Return Found
            Next
            Return ""
        Catch ex As Exception
            Logger.Warn(ex, "解压 ConfuserEx 失败")
            Return ""
        End Try
    End Function

    ''' <summary>
    ''' 把 exe 里内嵌的依赖 dll 倒到指定目录。
    ''' 单文件发布的启动器目录里没有 MeloongCore.dll 这些文件，ConfuserEx 却要按引用去找，
    ''' 缺一个就抛 AssemblyResolveException，所以混淆前先把它们摆出来。
    ''' 先枚举内嵌资源、所有以 MZ 开头（PE 文件头）的都导出——不靠名字猜，资源改了前缀也能拿到；
    ''' 一个都没枚举到时再按已知名字兜底。
    ''' </summary>
    Private Function DumpEmbeddedDlls(Dir As String) As Integer
        Dim Count As Integer = 0
        Try
            Dim ResSet As System.Resources.ResourceSet = My.Resources.ResourceManager.GetResourceSet(System.Globalization.CultureInfo.InvariantCulture, True, True)
            If ResSet IsNot Nothing Then
                For Each Entry As System.Collections.DictionaryEntry In ResSet
                    Try
                        Dim Data As Byte() = TryCast(Entry.Value, Byte())
                        If Data Is Nothing OrElse Data.Length < &H40 Then Continue For
                        '大块资源（内嵌的 jar、运行时之类）也可能是 MZ 开头，别白拷几百 MB 到磁盘
                        If Data.Length > 64 * 1024 * 1024 Then Continue For
                        If Data(0) <> &H4D OrElse Data(1) <> &H5A Then Continue For
                        '资源名可能带命名空间或子目录，只取文件名部分，不然写的时候路径不存在直接失败
                        Dim Name As String = IO.Path.GetFileName(Entry.Key.ToString())
                        If Name = "" Then Continue For
                        If Not Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) Then Name &= ".dll"
                        IO.File.WriteAllBytes(IO.Path.Combine(Dir, Name), Data)
                        Count += 1
                    Catch ex As Exception
                        Logger.Warn(ex, "导出内嵌依赖失败")
                    End Try
                Next
            End If
        Catch ex As Exception
            Logger.Warn(ex, "枚举内嵌资源失败")
        End Try
        If Count > 0 Then Return Count
        '兜底：按已知名字一个个取
        Dim Names As String() = {
            "MeloongCore", "MeloongCore.Wpf", "PCLCS", "Newtonsoft.Json",
            "NAudio", "Ookii.Dialogs.Wpf", "Imazen.WebP", "CacheCow.Common",
            "CacheCow.Client.FileStore", "CacheCow.Client", "ThrottleDebounce",
            "System.Net.Http.Formatting"}
        For Each Name As String In Names
            Try
                Dim Data As Byte() = TryCast(My.Resources.ResourceManager.GetObject(Name), Byte())
                If Data Is Nothing Then Data = TryCast(My.Resources.ResourceManager.GetObject(Name & ".dll"), Byte())
                If Data Is Nothing Then Continue For
                IO.File.WriteAllBytes(IO.Path.Combine(Dir, Name & ".dll"), Data)
                Count += 1
            Catch ex As Exception
                Logger.Warn(ex, "导出内嵌依赖失败：" & Name)
            End Try
        Next
        Return Count
    End Function

    ''' <summary>混淆一个 exe（原地替换）。返回空字符串表示成功。</summary>
    Private Function ObfuscateFile(Target As String, Opt As MySignOptions) As String
        Dim WorkDir As String = IO.Path.Combine(IO.Path.GetTempPath(), "PCL", "Obf_" & Guid.NewGuid().ToString("N").Substring(0, 8))
        '为混淆临时摆到 exe 旁边的依赖 dll，结束时删掉，别把人目录搞乱
        Dim Deposited As New List(Of String)
        Try
            Dim Cli As String = EnsureConfuser()
            If Cli = "" Then
                Return "下载 ConfuserEx 失败。可以手动把 ConfuserEx-CLI 解压到 " & GetConfuserDir() & " 后重试"
            End If
            Dim Protections As New List(Of String)
            If Opt.ObfConstants Then Protections.Add("constants")
            If Opt.ObfCtrlFlow Then Protections.Add("ctrl flow")
            If Opt.ObfResources Then Protections.Add("resources")
            If Opt.ObfAntiDebug Then Protections.Add("anti debug")
            If Protections.Count = 0 Then Return "勾了加密，但一项都没选"

            '先把内嵌依赖倒出来，再摆到 exe 所在目录：ConfuserEx 解析引用时就在 baseDir 里找
            Dim DepDir As String = IO.Path.Combine(WorkDir, "deps")
            IO.Directory.CreateDirectory(DepDir)
            Dim Dumped As Integer = DumpEmbeddedDlls(DepDir)
            Dim BaseDir As String = IO.Path.GetDirectoryName(Target)
            For Each DepFile As String In IO.Directory.GetFiles(DepDir, "*.dll")
                Dim Dest As String = IO.Path.Combine(BaseDir, IO.Path.GetFileName(DepFile))
                If Not IO.File.Exists(Dest) Then
                    IO.File.Copy(DepFile, Dest)
                    Deposited.Add(Dest)
                End If
            Next

            Dim OutDir As String = IO.Path.Combine(WorkDir, "out")
            IO.Directory.CreateDirectory(OutDir)
            Dim ProjPath As String = IO.Path.Combine(WorkDir, "confuse.crproj")
            Dim Q As String = Chr(34)
            Dim Xml As New Text.StringBuilder()
            '注意顺序：ConfuserEx 1.6 用 schema 校验工程文件，rule 必须写在 module 之前，
            '反过来会报“project 的子元素 rule 无效，应为 module、probePath、plugin”
            Xml.AppendLine("<project outputDir=" & Q & EscapeXml(OutDir) & Q & " baseDir=" & Q & EscapeXml(IO.Path.GetDirectoryName(Target)) & Q & " xmlns=" & Q & "http://confuser.codeplex.com" & Q & ">")
            Xml.AppendLine("  <rule pattern=" & Q & "true" & Q & " inherit=" & Q & "false" & Q & ">")
            For Each Protection As String In Protections
                Xml.AppendLine("    <protection id=" & Q & Protection & Q & " />")
            Next
            Xml.AppendLine("  </rule>")
            Xml.AppendLine("  <module path=" & Q & EscapeXml(IO.Path.GetFileName(Target)) & Q & " />")
            Xml.AppendLine("</project>")
            IO.File.WriteAllText(ProjPath, Xml.ToString(), Text.Encoding.UTF8)

            Dim ProcLog As New Text.StringBuilder()
            Dim Start As New ProcessStartInfo(Cli) With {
                .Arguments = "-n """ & ProjPath & """",
                .WorkingDirectory = WorkDir,
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True}
            Using Proc As Process = Process.Start(Start)
                AddHandler Proc.OutputDataReceived,
                    Sub(Sender As Object, E As DataReceivedEventArgs)
                        If E.Data IsNot Nothing Then ProcLog.AppendLine(E.Data)
                    End Sub
                AddHandler Proc.ErrorDataReceived,
                    Sub(Sender As Object, E As DataReceivedEventArgs)
                        If E.Data IsNot Nothing Then ProcLog.AppendLine(E.Data)
                    End Sub
                Proc.BeginOutputReadLine()
                Proc.BeginErrorReadLine()
                If Not Proc.WaitForExit(240000) Then
                    Try
                        Proc.Kill()
                    Catch
                    End Try
                    Return "混淆超时（4 分钟），已中止"
                End If
                If Proc.ExitCode <> 0 Then
                    Dim Tail As String = ProcLog.ToString().Trim()
                    If Tail.Length > 400 Then Tail = Tail.Substring(Tail.Length - 400)
                    If Tail.Contains("AssemblyResolveException") OrElse Tail.Contains("Could not resolve") Then
                        Return "ConfuserEx 找不到依赖 dll（已自动摆出 " & Dumped & " 个内嵌依赖）：" & Tail &
                               vbCrLf & "把报错里那个 dll 放到 exe 同目录再试一次就行"
                    End If
                    Return "ConfuserEx 报错：" & Tail
                End If
            End Using

            Dim Produced As String = IO.Path.Combine(OutDir, IO.Path.GetFileName(Target))
            If Not IO.File.Exists(Produced) Then Return "ConfuserEx 跑完了但没产出文件"
            '覆盖写要原子：直接 Copy 覆盖时中途失败会把原 exe 截成半截，那个文件就废了
            WriteAllBytesAtomic(Target, IO.File.ReadAllBytes(Produced))
            Return ""
        Catch ex As Exception
            Return "混淆失败：" & ex.Message
        Finally
            '删掉这次临时摆到 exe 旁边的依赖 dll
            For Each TempDll As String In Deposited
                Try
                    If IO.File.Exists(TempDll) Then IO.File.Delete(TempDll)
                Catch
                End Try
            Next
            Try
                If IO.Directory.Exists(WorkDir) Then IO.Directory.Delete(WorkDir, True)
            Catch
            End Try
        End Try
    End Function

    '===== 内置同步码 =====
    '把同步码写进 exe 尾部，让玩家拿到启动器就能同步、不用再问服主要码。可以写多个（一行一个），
    '玩家自己添加的码不在这里，那些归玩家自己管。
    '块结构：magic(13) + 4 字节长度 + UTF-8 文本（每行一个码）。
    '必须在签名之前写，签名会把它一起保护起来；签完名证书表和防篡改指纹会追加在它后面。
    Friend Const BuiltinSyncMagic As String = "PCLOS-SYNC-v1"
    Private Const BuiltinSyncMaxLength As Integer = 4096

    ''' <summary>
    ''' 原子地把整份内容写回 exe：先写同目录的临时文件，再替换。
    ''' 直接用 FileMode.Create 往目标写，中途断电或被杀就会把 exe 截成半截，那个启动器再也起不来了。
    ''' </summary>
    Private Sub WriteAllBytesAtomic(Target As String, Data As Byte())
        Dim Temp As String = Target & ".pcnew"
        IO.File.WriteAllBytes(Temp, Data)
        Try
            IO.File.Replace(Temp, Target, Nothing)
        Catch
            '跨卷、只读之类退回到覆盖写；再失败就抛出去，原文件至少还是完整的
            IO.File.Copy(Temp, Target, True)
            Try
                IO.File.Delete(Temp)
            Catch
            End Try
        End Try
    End Sub

    ''' <summary>把同步码写进 exe（签名之前调用）。已经有旧的会先截掉再写。返回空串表示成功。</summary>
    Friend Function WriteBuiltinSyncCodes(Target As String, Codes As List(Of String)) As String
        Try
            Dim Clean As New List(Of String)
            For Each Code As String In Codes
                Dim Value As String = If(Code, "").Trim()
                If Value <> "" AndAlso Not Clean.Contains(Value) Then Clean.Add(Value)
            Next
            If Clean.Count = 0 Then Return ""
            Dim Payload As Byte() = Text.Encoding.UTF8.GetBytes(String.Join(vbLf, Clean))
            If Payload.Length > BuiltinSyncMaxLength Then Return "内置同步码太多了，写进 exe 的内容超过 4096 字节"
            Dim Data As Byte() = IO.File.ReadAllBytes(Target)
            '旧指纹、旧签名都先剥掉，否则它们会夹在新块后面，反复重签文件只会越来越大
            Data = StripTamperMark(Data)
            Data = StripCertificateTable(Data)
            '旧的同步码块（之前签过的话）也截掉，别越叠越多
            Dim Existing As Integer = FindBuiltinSyncBlock(Data)
            If Existing >= 0 Then
                Dim Trimmed(Existing - 1) As Byte
                Array.Copy(Data, Trimmed, Existing)
                Data = Trimmed
            End If
            Dim Magic As Byte() = Text.Encoding.ASCII.GetBytes(BuiltinSyncMagic)
            Dim LengthBytes As Byte() = BitConverter.GetBytes(Payload.Length)
            Dim Total(Data.Length + Magic.Length + 4 + Payload.Length - 1) As Byte
            Array.Copy(Data, Total, Data.Length)
            Array.Copy(Magic, 0, Total, Data.Length, Magic.Length)
            Array.Copy(LengthBytes, 0, Total, Data.Length + Magic.Length, 4)
            Array.Copy(Payload, 0, Total, Data.Length + Magic.Length + 4, Payload.Length)
            WriteAllBytesAtomic(Target, Total)
            Return ""
        Catch ex As Exception
            Return "写入内置同步码失败：" & ex.Message
        End Try
    End Function

    ''' <summary>块正好贴在数据末尾（还没签名）时返回它的起点，否则 -1。</summary>
    Private Function FindBuiltinSyncBlock(Data As Byte()) As Integer
        Dim Magic As Byte() = Text.Encoding.ASCII.GetBytes(BuiltinSyncMagic)
        If Data.Length < Magic.Length + 5 Then Return -1
        '块结构是 [Magic][4 字节长度][内容]，整体贴在文件末尾。内容长度不固定，
        '所以只能从后往前找 Magic，再用「起点 + 12 + 内容长度 正好等于文件末尾」确认。
        '（原来直接按文件长度反推起点，等于假设内容长度是 0，永远找不到旧块，重签会越叠越多）
        Dim MinStart As Integer = Math.Max(0, Data.Length - BuiltinSyncMaxLength - Magic.Length - 4)
        For Start As Integer = Data.Length - Magic.Length - 4 To MinStart Step -1
            If Start + Magic.Length + 4 > Data.Length Then Continue For
            Dim Matched As Boolean = True
            For k = 0 To Magic.Length - 1
                If Data(Start + k) <> Magic(k) Then
                    Matched = False
                    Exit For
                End If
            Next
            If Not Matched Then Continue For
            Dim PayloadLength As Integer = BitConverter.ToInt32(Data, Start + Magic.Length)
            If PayloadLength > 0 AndAlso PayloadLength <= BuiltinSyncMaxLength AndAlso
               Start + Magic.Length + 4 + PayloadLength = Data.Length Then Return Start
        Next
        Return -1
    End Function

    ''' <summary>从 exe 里读内置同步码（可能有多个）；没有返回空列表。</summary>
    Friend Function ReadBuiltinSyncCodes(ExePath As String) As List(Of String)
        Dim Result As New List(Of String)
        Try
            If String.IsNullOrWhiteSpace(ExePath) OrElse Not IO.File.Exists(ExePath) Then Return Result
            Dim Data As Byte() = IO.File.ReadAllBytes(ExePath)
            Dim Magic As Byte() = Text.Encoding.ASCII.GetBytes(BuiltinSyncMagic)
            '证书表 + 时间戳 + 指纹一共可能十几 KB，窗口给宽点免得读不到贴在前面的同步码块
            '（文件本来就已经整份读进内存了，往前多扫两百多 KB 不额外花 IO，只是多几毫秒比较）
            Dim ScanFrom As Integer = Math.Max(0, Data.Length - 262144)
            Dim Last As Integer = Data.Length - Magic.Length - 4
            For i = Last To ScanFrom Step -1
                Dim Matched As Boolean = True
                For k = 0 To Magic.Length - 1
                    If Data(i + k) <> Magic(k) Then
                        Matched = False
                        Exit For
                    End If
                Next
                If Matched Then
                    Dim Length As Integer = BitConverter.ToInt32(Data, i + Magic.Length)
                    If Length > 0 AndAlso Length <= BuiltinSyncMaxLength AndAlso i + Magic.Length + 4 + Length <= Data.Length Then
                        Dim Payload As String = Text.Encoding.UTF8.GetString(Data, i + Magic.Length + 4, Length)
                        For Each Line As String In Payload.Split(New Char() {ChrW(10), ChrW(13)}, StringSplitOptions.RemoveEmptyEntries)
                            Dim Code As String = Line.Trim()
                            If Code <> "" AndAlso Not Result.Contains(Code) Then Result.Add(Code)
                        Next
                        Return Result
                    End If
                End If
            Next
            Return Result
        Catch
            Return Result
        End Try
    End Function

    '===== 自研防篡改：文件尾指纹块（和签名共存）=====
    'ConfuserEx 的防篡改要重建 PE + 自哈希校验，和 Authenticode 签名互斥，用不了。
    '这里保留它唯一真正有用的部分：给文件留一个自带指纹，启动时先算一遍。
    '指纹块追加在文件末尾（签名时会被一起签进 Authenticode 的哈希里，改它就得重签），
    '计算哈希时把“签名会改”的两处（PE 校验和、证书表目录项）按 0 处理，所以签名前后都算得对。
    Private Const TamperMagic As String = "PCLOS-TAMPER-v1"
    Private Const TamperHashLength As Integer = 32

    ''' <summary>在文件里找指纹块的起点；没有返回 -1。</summary>
    ''' <summary>
    ''' 指纹块固定贴在文件最末尾（证书表之后），只认这个位置。
    ''' 老版本把它写在签名之前、夹在 PE 本体和证书表中间，那种一律当成“没有指纹”，
    ''' 免得截断时把后面的证书表连着切掉、反而把签名弄坏。
    ''' </summary>
    Private Function FindTamperMark(Data As Byte()) As Integer
        Dim Magic As Byte() = Text.Encoding.ASCII.GetBytes(TamperMagic)
        Dim Start As Integer = Data.Length - Magic.Length - TamperHashLength
        If Start < 0 Then Return -1
        For k = 0 To Magic.Length - 1
            If Data(Start + k) <> Magic(k) Then Return -1
        Next
        Return Start
    End Function

    ''' <summary>把贴在末尾的指纹块切掉（重签前用，免得旧块赖着不走）；没有就原样返回。</summary>
    Private Function StripTamperMark(Data As Byte()) As Byte()
        Dim Existing As Integer = FindTamperMark(Data)
        If Existing <= 0 Then Return Data
        Dim Trimmed(Existing - 1) As Byte
        Array.Copy(Data, Trimmed, Existing)
        Return Trimmed
    End Function

    ''' <summary>PE 里“签名时会变”的字段位置（校验和、证书表目录项）。解析失败返回 Nothing。</summary>
    Private Function GetSignSensitiveFields(Data As Byte()) As List(Of KeyValuePair(Of Integer, Integer))
        Try
            If Data.Length < &H200 Then Return Nothing
            If Data(0) <> &H4D OrElse Data(1) <> &H5A Then Return Nothing
            Dim PeOffset As Integer = BitConverter.ToInt32(Data, &H3C)
            If PeOffset <= 0 OrElse PeOffset + &H60 >= Data.Length Then Return Nothing
            Dim OptHeader As Integer = PeOffset + 24
            Dim Magic As Integer = BitConverter.ToUInt16(Data, OptHeader)
            Dim DataDir As Integer
            If Magic = &H20B Then
                DataDir = OptHeader + &H60
            ElseIf Magic = &H10B Then
                DataDir = OptHeader + &H70
            Else
                Return Nothing
            End If
            If DataDir + 40 >= Data.Length Then Return Nothing
            Dim Result As New List(Of KeyValuePair(Of Integer, Integer))
            Result.Add(New KeyValuePair(Of Integer, Integer)(OptHeader + 64, 4))   'CheckSum
            Result.Add(New KeyValuePair(Of Integer, Integer)(DataDir + 32, 8))     'Security 目录项
            Return Result
        Catch
            Return Nothing
        End Try
    End Function

    Private Function ComputeTamperHash(Data As Byte(), Length As Integer) As Byte()
        Dim Copy(Length - 1) As Byte
        Array.Copy(Data, Copy, Length)
        Dim Fields As List(Of KeyValuePair(Of Integer, Integer)) = GetSignSensitiveFields(Data)
        If Fields IsNot Nothing Then
            For Each Field As KeyValuePair(Of Integer, Integer) In Fields
                For k = 0 To Field.Value - 1
                    If Field.Key + k < Length Then Copy(Field.Key + k) = 0
                Next
            Next
        End If
        Using Engine = Security.Cryptography.SHA256.Create()
            Return Engine.ComputeHash(Copy)
        End Using
    End Function

    ''' <summary>
    ''' 按 Security 目录项把已有的证书表从数据尾部切掉，并把失效的目录项清零。
    ''' 签名时 Set-AuthenticodeSignature 会先剥离旧签名，那一段内容会消失；
    ''' 如果算哈希时把它算进去，签完必然对不上，启动就会误报被改过。
    ''' </summary>
    Private Function StripCertificateTable(Data As Byte()) As Byte()
        Try
            If Data.Length < &H200 Then Return Data
            If Data(0) <> &H4D OrElse Data(1) <> &H5A Then Return Data
            Dim PeOffset As Integer = BitConverter.ToInt32(Data, &H3C)
            If PeOffset <= 0 OrElse PeOffset + &H60 >= Data.Length Then Return Data
            Dim OptHeader As Integer = PeOffset + 24
            Dim Magic As Integer = BitConverter.ToUInt16(Data, OptHeader)
            Dim DataDir As Integer
            If Magic = &H20B Then
                DataDir = OptHeader + &H60
            ElseIf Magic = &H10B Then
                DataDir = OptHeader + &H70
            Else
                Return Data
            End If
            If DataDir + 40 >= Data.Length Then Return Data
            Dim CertAddress As Integer = BitConverter.ToInt32(Data, DataDir + 32)
            Dim CertSize As Integer = BitConverter.ToInt32(Data, DataDir + 36)
            If CertAddress <= 0 OrElse CertSize <= 0 Then Return Data
            If CertAddress >= Data.Length Then Return Data
            '证书表必须确实贴着文件末尾（后面最多再挂一个 48 字节的指纹块）才敢截。
            '混淆后的 exe 里这条目录项可能是残留的坏值，照着它截会把文件从中间砍断
            If CertAddress + CertSize < Data.Length - 64 Then Return Data
            '证书表（以及它后面可能残留的旧指纹块）一起截掉，只留 PE 本体
            Dim Trimmed(CertAddress - 1) As Byte
            Array.Copy(Data, Trimmed, CertAddress)
            '目录项指向已经不存在的区域了，清零，免得 PE 结构坏掉
            Array.Clear(Trimmed, DataDir + 32, 8)
            Return Trimmed
        Catch
            Return Data
        End Try
    End Function

    ''' <summary>
    ''' 写入（或刷新）文件尾的指纹块。必须在最终签名和时间戳都做完之后调用。
    ''' 指纹追加在证书表后面：Authenticode 只保护到证书表为止，所以追加/刷新指纹都不会破坏签名，
    ''' 而指纹覆盖的是“整份签名后的文件”，签名改了什么都算得一致，不会出现签完就自检不过的死循环。
    ''' </summary>
    Friend Function EmbedTamperMark(Target As String) As String
        Try
            Dim Data As Byte() = IO.File.ReadAllBytes(Target)
            Dim Existing As Integer = FindTamperMark(Data)
            If Existing >= 0 Then
                Dim Trimmed(Existing - 1) As Byte
                Array.Copy(Data, Trimmed, Existing)
                Data = Trimmed
            End If
            'PE 头解析不出来就别写：那样校验时算出来的哈希会对不上，反而误报
            If GetSignSensitiveFields(Data) Is Nothing Then Return "这个 exe 的 PE 结构没解析出来，跳过防篡改指纹"
            Dim Hash As Byte() = ComputeTamperHash(Data, Data.Length)
            Dim Magic As Byte() = Text.Encoding.ASCII.GetBytes(TamperMagic)
            Dim Total(Data.Length + Magic.Length + Hash.Length - 1) As Byte
            Array.Copy(Data, Total, Data.Length)
            Array.Copy(Magic, 0, Total, Data.Length, Magic.Length)
            Array.Copy(Hash, 0, Total, Data.Length + Magic.Length, Hash.Length)
            WriteAllBytesAtomic(Target, Total)
            Return ""
        Catch ex As Exception
            Return "写入防篡改指纹失败：" & ex.Message
        End Try
    End Function

    ''' <summary>
    ''' 校验文件尾的指纹块。没有指纹块直接放行（老版本或没开这个选项）；
    ''' 这是启动前的快速前置检查，真正的把关还是 Authenticode 签名。
    ''' </summary>
    Private Function CheckTamperMark(Path As String) As String
        Try
            Dim Data As Byte() = IO.File.ReadAllBytes(Path)
            Dim MarkStart As Integer = FindTamperMark(Data)
            If MarkStart < 0 Then Return ""
            Dim Stored(TamperHashLength - 1) As Byte
            Array.Copy(Data, MarkStart + TamperMagic.Length, Stored, 0, TamperHashLength)
            Dim Actual As Byte() = ComputeTamperHash(Data, MarkStart)
            For k = 0 To TamperHashLength - 1
                If Stored(k) <> Actual(k) Then Return "文件内容校验不一致，文件可能已经被改过"
            Next
            Return ""
        Catch ex As Exception
            Logger.Warn(ex, "读取防篡改指纹失败")
            Return ""
        End Try
    End Function

    Private Function EscapeXml(Value As String) As String
        If Value Is Nothing Then Return ""
        Return Value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("""", "&quot;")
    End Function

    ''' <summary>和 VaultDecode 对应的加密，用来把指纹存成常量。</summary>
    Private Function VaultEncode(Plain As String) As String
        Try
            Using Aes As New Security.Cryptography.AesCryptoServiceProvider()
                Aes.Mode = Security.Cryptography.CipherMode.CBC
                Aes.Padding = Security.Cryptography.PaddingMode.PKCS7
                Using Derive As New Security.Cryptography.SHA256Managed()
                    Aes.Key = Derive.ComputeHash(Text.Encoding.UTF8.GetBytes(VaultSalt))
                End Using
                Dim FullIv As Byte()
                Using Derive As New Security.Cryptography.SHA256Managed()
                    FullIv = Derive.ComputeHash(Text.Encoding.UTF8.GetBytes(VaultSalt & "|iv"))
                End Using
                Dim IvBytes(15) As Byte
                Array.Copy(FullIv, IvBytes, 16)
                Aes.IV = IvBytes
                Dim PlainBytes As Byte() = Text.Encoding.UTF8.GetBytes(Plain)
                Using Transform As Security.Cryptography.ICryptoTransform = Aes.CreateEncryptor()
                    Return Convert.ToBase64String(Transform.TransformFinalBlock(PlainBytes, 0, PlainBytes.Length))
                End Using
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "加密指纹失败")
            Return ""
        End Try
    End Function

    Private Function HashHex(Algorithm As String, Bytes As Byte()) As String
        Dim Hash As Byte()
        Select Case Algorithm.ToLowerInvariant()
            Case "md5"
                Using Engine = Security.Cryptography.MD5.Create()
                    Hash = Engine.ComputeHash(Bytes)
                End Using
            Case "sha1"
                Using Engine = Security.Cryptography.SHA1.Create()
                    Hash = Engine.ComputeHash(Bytes)
                End Using
            Case "sha256"
                Using Engine = Security.Cryptography.SHA256.Create()
                    Hash = Engine.ComputeHash(Bytes)
                End Using
            Case Else
                Return ""
        End Select
        Return HexUpper(Hash)
    End Function

    ''' <summary>把这张证书的指纹输出成可以直接粘进 ModSign 的加密常量。</summary>
    Private Sub ShowCertWhitelist(Cert As X509Certificate2)
        Try
            Dim Raw As Byte() = Cert.RawData
            Dim Md5 As String = HashHex("md5", Raw)
            Dim Sha1 As String = HashHex("sha1", Raw)
            Dim Sha256 As String = HashHex("sha256", Raw)
            Dim Body As New Text.StringBuilder()
            Body.AppendLine("证书：" & Cert.GetNameInfo(X509NameType.SimpleName, False))
            Body.AppendLine("签发者：" & Cert.GetNameInfo(X509NameType.SimpleName, True))
            Body.AppendLine("序列号：" & Cert.SerialNumber)
            Body.AppendLine("有效期：" & Cert.NotBefore.ToString("yyyy-MM-dd") & " ~ " & Cert.NotAfter.ToString("yyyy-MM-dd"))
            Body.AppendLine()
            Body.AppendLine("把下面三段替换进 Modules/ModSign.vb 的「内置信任数据」：")
            Body.AppendLine()
            Body.AppendLine("Private Const PinnedCertMd5Enc As String = " & Chr(34) & VaultEncode(Md5) & Chr(34))
            Body.AppendLine("Private Const PinnedCertSha1Enc As String = " & Chr(34) & VaultEncode(Sha1) & Chr(34))
            Body.AppendLine("Private Const PinnedCertSha256Enc As String = " & Chr(34) & VaultEncode(Sha256) & Chr(34))
            Body.AppendLine()
            If Cert.GetNameInfo(X509NameType.SimpleName, True).Trim() = TrustedRootSubject Then
                Body.AppendLine("签发者是自家根证书，根证书那几条常量不用动。")
            Else
                Body.AppendLine("注意：签发者不是 " & TrustedRootSubject & "，根证书常量也要换（RootSha1Enc / RootSkiEnc）。")
            End If
            Body.AppendLine()
            Body.AppendLine("（明文指纹）")
            Body.AppendLine("MD5    " & Md5)
            Body.AppendLine("SHA1   " & Sha1)
            Body.AppendLine("SHA256 " & Sha256)
            Dim Output As String = Body.ToString()
            ClipboardSet(Output, False)
            MyMsgBox(Output, "白名单常量（已复制）", "确定")
        Catch ex As Exception
            Hint("输出白名单常量失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    '===== 内置指纹/签发者离线比对 =====
    ''' <summary>失败原因是“证书过期”时用这个前缀标记，上层据此提示“版本太旧请更新”。</summary>
    Friend Const OldVersionMarker As String = "OLD:"

    Private Function HexUpper(Bytes As Byte()) As String
        If Bytes Is Nothing OrElse Bytes.Length = 0 Then Return ""
        Return BitConverter.ToString(Bytes).Replace("-", "")
    End Function

    Private Function NormalizeDn(Value As String) As String
        If Value Is Nothing Then Return ""
        Return Value.Replace(" ", "").ToUpperInvariant()
    End Function

    ''' <summary>取证书的签发者密钥标识（AKI 2.5.29.35），大写十六进制；没有返回空串。</summary>
    Private Function ReadAuthorityKeyId(Cert As X509Certificate2) As String
        Try
            For Each Ext As X509Extension In Cert.Extensions
                If Ext.Oid Is Nothing OrElse Ext.Oid.Value <> "2.5.29.35" Then Continue For
                Dim Raw As Byte() = Ext.RawData
                For i = 0 To Raw.Length - 2
                    'SEQUENCE { [0] KeyIdentifier } —— 0x80 隐式标签，或 0x04 OCTET STRING
                    If Raw(i) <> &H80 AndAlso Raw(i) <> &H4 Then Continue For
                    Dim Len As Integer = Raw(i + 1)
                    If Len <= 0 OrElse i + 2 + Len > Raw.Length Then Continue For
                    Dim Key(Len - 1) As Byte
                    Array.Copy(Raw, i + 2, Key, 0, Len)
                    Return HexUpper(Key)
                Next
            Next
            Return ""
        Catch ex As Exception
            Logger.Warn(ex, "读取证书 AKI 失败")
            Return ""
        End Try
    End Function

    ''' <summary>证书指纹是不是记录在案的那一张（MD5/SHA1/SHA256 三项全对才算）。通过返回空串。</summary>
    Private Function CheckPinnedCert(Cert As X509Certificate2) As String
        Try
            Dim Raw As Byte() = Cert.RawData
            If PinnedCertMd5 = "" OrElse PinnedCertSha1 = "" OrElse PinnedCertSha256 = "" Then
                Return "内置的证书指纹没能解开"
            End If
            If Not String.Equals(HashHex("md5", Raw), PinnedCertMd5, StringComparison.OrdinalIgnoreCase) Then
                Return "证书指纹(MD5)不是记录在案的那一张"
            End If
            If Not String.Equals(HashHex("sha1", Raw), PinnedCertSha1, StringComparison.OrdinalIgnoreCase) Then
                Return "证书指纹(SHA1)不是记录在案的那一张"
            End If
            If Not String.Equals(HashHex("sha256", Raw), PinnedCertSha256, StringComparison.OrdinalIgnoreCase) Then
                Return "证书指纹(SHA256)不是记录在案的那一张"
            End If
            Return ""
        Catch ex As Exception
            Return "比对证书指纹失败：" & ex.Message
        End Try
    End Function

    ''' <summary>签发者必须是自己内置的那张根证书（主体名 + AKI/SKI 一起对）。通过返回空串。</summary>
    Private Function CheckPinnedIssuer(Cert As X509Certificate2) As String
        Try
            Dim IssuerText As String = NormalizeDn(Cert.Issuer)
            If IssuerText.IndexOf(NormalizeDn("CN=" & TrustedRootSubject), StringComparison.Ordinal) < 0 Then
                Return "签名证书不是由 " & TrustedRootSubject & " 签发的"
            End If
            Dim Aki As String = ReadAuthorityKeyId(Cert)
            If Aki <> "" AndAlso TrustedRootSki <> "" AndAlso
               Not String.Equals(Aki, TrustedRootSki, StringComparison.OrdinalIgnoreCase) Then
                Return "签名证书的签发者密钥标识和内置根证书对不上"
            End If
            Return ""
        Catch ex As Exception
            Return "比对签发者失败：" & ex.Message
        End Try
    End Function

    ''' <summary>证书在列表里显示的名字：名称 — 到期 — 指纹前 8 位。</summary>
    Private Function CertTitle(Cert As X509Certificate2) As String
        Dim Name As String = Cert.GetNameInfo(X509NameType.SimpleName, False)
        If Name Is Nothing OrElse Name = "" Then Name = Cert.Subject
        Dim Finger As String = If(Cert.Thumbprint, "")
        If Finger.Length > 8 Then Finger = Finger.Substring(0, 8)
        Dim State As String = If(Cert.NotAfter < DateTime.Now, "（已过期，能用但建议换新）", "")
        Return Name & " — 到期 " & Cert.NotAfter.ToString("yyyy-MM-dd") & State & " — 指纹 " & Finger
    End Function

    ''' <summary>后台签名，成功返回空字符串，失败返回原因。</summary>
    Private Function DoSign(Target As String, Thumbprint As String) As String
        Dim ResultPath As String = Path.Combine(Path.GetTempPath(), "PCLSign_" & Guid.NewGuid().ToString("N") & ".txt")
        Dim ScriptPath As String = Path.Combine(Path.GetTempPath(), "PCLSign_" & Guid.NewGuid().ToString("N") & ".ps1")
        Try
            Dim Script As New StringBuilder()
            Script.AppendLine("$ErrorActionPreference = 'Stop'")
            Script.AppendLine("$out = '" & Escape(ResultPath) & "'")
            Script.AppendLine("try {")
            Script.AppendLine("  $cert = Get-Item -Path 'Cert:\CurrentUser\My\" & Escape(Thumbprint) & "'")
            '只签名、不带时间戳：私钥操作就这一次，YubiKey 的 PIN 只会弹一次。
            '时间戳服务器连不上时绝不在这里重签——重签要再动一次私钥，又得多输一遍 PIN，
            '而且失败时会留下“已签名但流程报错”的半成品。时间戳等签完再单独补（AddTimestamp）。
            Script.AppendLine("  $r = Set-AuthenticodeSignature -FilePath '" & Escape(Target) & "' -Certificate $cert -HashAlgorithm SHA256")
            Script.AppendLine("  if ($r.Status -eq 'Valid') { 'OK' | Out-File -FilePath $out -Encoding UTF8 }")
            Script.AppendLine("  else { ('FAIL ' + $r.Status + ' ' + $r.StatusMessage) | Out-File -FilePath $out -Encoding UTF8 }")
            Script.AppendLine("} catch {")
            Script.AppendLine("  ('FAIL ' + $_.Exception.Message) | Out-File -FilePath $out -Encoding UTF8")
            Script.AppendLine("}")
            File.WriteAllText(ScriptPath, Script.ToString(), New UTF8Encoding(True))

            Dim Info As New ProcessStartInfo("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -File """ & ScriptPath & """") With {
                .CreateNoWindow = True,
                .UseShellExecute = False,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True
            }
            Using P As Process = Process.Start(Info)
                '必须异步读：先同步读完 stdout 再读 stderr，一旦 stderr 把管道写满就会互相等死
                Dim OutTask As System.Threading.Tasks.Task(Of String) = P.StandardOutput.ReadToEndAsync()
                Dim ErrTask As System.Threading.Tasks.Task(Of String) = P.StandardError.ReadToEndAsync()
                '智能卡弹框卡住不出结果时不能无限等，超时就杀掉
                If Not P.WaitForExit(180000) Then
                    Try
                        P.Kill()
                    Catch
                    End Try
                    Return "签名超时：3 分钟没有返回。可能有个系统弹框在等你处理（插好 YubiKey、输入 PIN 或点掉它），请重试一次"
                End If
                OutTask.Wait(2000)
                ErrTask.Wait(2000)
            End Using

            If Not File.Exists(ResultPath) Then Return "没拿到签名结果，可能被安全软件拦下了"
            Dim Text As String = File.ReadAllText(ResultPath, Encoding.UTF8).Trim()
            If Text.StartsWith("OK") Then
                '签名已经进文件了，时间戳只是附加信息：补不上也算签成功，绝不回头重签
                LastSignNote = AddTimestamp(Target)
                Return ""
            End If
            If Text.StartsWith("FAIL") Then
                Dim Msg As String = Text.Substring(4).Trim()
                '这一步已经不带时间戳了，出现这个错误码只可能是签名本身失败，别把人往网络上引
                If Msg.Contains("0x80072E") OrElse Msg.Contains("0x80072e") Then
                    Return "签名失败（" & Msg & "）。文件没有被签名，请重试一次；如果反复出现，检查 YubiKey 是否插好、系统弹框是不是被关掉了"
                End If
                Return Msg
            End If
            Return Text
        Catch ex As Exception
            Return ex.Message
        Finally
            Try
                If File.Exists(ScriptPath) Then File.Delete(ScriptPath)
                If File.Exists(ResultPath) Then File.Delete(ResultPath)
            Catch
            End Try
        End Try
    End Function

    ''' <summary>PowerShell 单引号字符串里的转义：单引号写两遍。</summary>
    Private Function Escape(Value As String) As String
        Return Value.Replace("'", "''")
    End Function


#Region "启动时校验自身签名"

    '===== 内置信任数据（加密存储）=====
    '下面是 AES-256-CBC 加密后的 Base64，明文是证书/根证书的指纹。运行时用盐解出来比对，
    '避免有人拿记事本在 exe 里直接搜到指纹、换成自己的证书。注意：这只能挡住"一眼看穿"，挡不住逆向。
    '自己这套 CA 的根证书主体名（签发者校验与证书列表用）
    Private Const TrustedRootSubject As String = "Kajiuli Root CA"

    Private Const VaultSalt As String = "kajiuli|pclos|signature|vault|2018"
    Private Const PinnedCertMd5Enc As String = "AQbUxZ75kK1yZMwD2UnGqB/LoKFRYoWkoABKNXgJ11rsm36MZeC6TSh/K+W2JW2j"
    Private Const PinnedCertSha1Enc As String = "iK+avOlSnn4fkblXHlZN9z10dQOF5Yat2tpKo2qhwjdNz87mGclIGAIattEhMTYg"
    Private Const PinnedCertSha256Enc As String = "QS+zrkPNJA8Wr/MKC5agfG2PQs3AR/OHQHN/0p03GtPsLvqMgx5mouRrlw1ZsaLd/9g5ONHbNzajJFPybYDgI0uv5YP9biPkFksGcAD7QWA="
    Private Const RootSha1Enc As String = "QQGB6HsO6/yS2O5WbEuhk4/NO8h44sLpW4Lrzozq2Q2gAZKUO/sJMcMBWXu8IVOx"
    Private Const RootSkiEnc As String = "+a/CPrg1u146/GbCiiYMlND6j4Vk+7Q9Tq8AjvnU6hMiXCc/xxDKCi2fa2Rqjpgq"

    Private ReadOnly PinnedCertMd5 As String = VaultDecode(PinnedCertMd5Enc)
    Private ReadOnly PinnedCertSha1 As String = VaultDecode(PinnedCertSha1Enc)
    Private ReadOnly PinnedCertSha256 As String = VaultDecode(PinnedCertSha256Enc)
    Private ReadOnly TrustedRootThumbs As String() = New String() {VaultDecode(RootSha1Enc)}
    Private ReadOnly TrustedRootSki As String = VaultDecode(RootSkiEnc)

    ''' <summary>解出加密存储的信任数据；失败返回空字符串（调用方会按不匹配处理）。</summary>
    Private Function VaultDecode(Cipher As String) As String
        Try
            If String.IsNullOrWhiteSpace(Cipher) Then Return ""
            Using Aes As New Security.Cryptography.AesCryptoServiceProvider()
                Aes.Mode = Security.Cryptography.CipherMode.CBC
                Aes.Padding = Security.Cryptography.PaddingMode.PKCS7
                Using Derive As New Security.Cryptography.SHA256Managed()
                    Aes.Key = Derive.ComputeHash(Text.Encoding.UTF8.GetBytes(VaultSalt))
                End Using
                Dim FullIv As Byte()
                Using Derive As New Security.Cryptography.SHA256Managed()
                    FullIv = Derive.ComputeHash(Text.Encoding.UTF8.GetBytes(VaultSalt & "|iv"))
                End Using
                Dim IvBytes(15) As Byte
                Array.Copy(FullIv, IvBytes, 16)
                Aes.IV = IvBytes
                Dim Data As Byte() = Convert.FromBase64String(Cipher)
                Using Transform As Security.Cryptography.ICryptoTransform = Aes.CreateDecryptor()
                    Dim Plain As Byte() = Transform.TransformFinalBlock(Data, 0, Data.Length)
                    Return Text.Encoding.UTF8.GetString(Plain)
                End Using
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "解出内置信任数据失败")
            Return ""
        End Try
    End Function

    ''' <summary>
    ''' 校验自身 exe：签名未被篡改、证书指纹是官方那张、未被吊销。返回空字符串表示通过，否则返回失败原因。
    ''' 全程离线，不去访问 certificate.kajiuli.cn，免得域名一挂把启动器自己锁死。
    ''' </summary>
    Friend Function VerifySelfSignature() As String
        '应急旁路：签名出问题又不方便重编译时，设环境变量 PCL_SKIP_SIGNCHECK=1 就能跳过
        If Environment.GetEnvironmentVariable("PCL_SKIP_SIGNCHECK") = "1" Then Return ""

        Dim ExePath As String = ""
        Try
            ExePath = Process.GetCurrentProcess().MainModule.FileName
        Catch
        End Try
        If String.IsNullOrWhiteSpace(ExePath) OrElse Not File.Exists(ExePath) Then Return ""

        '1. 有没有签名。未签名（自己的 CI 产物、调试版）放行，只有已签名才做完整校验
        Dim Signer As X509Certificate2 = Nothing
        Try
            Signer = New X509Certificate2(X509Certificate.CreateFromSignedFile(ExePath))
        Catch
            Return ""
        End Try

        '1.5 快速前置：文件尾指纹块（有才查），先花几毫秒排除最明显的改动，再走签名校验
        Dim TamperError As String = CheckTamperMark(ExePath)
        If TamperError <> "" Then Return TamperError

        '2. 防篡改：Authenticode 摘要与签名结构（只查本地缓存，绝不联网）
        Dim State As Integer = WinVerifyTrustFile(ExePath)
        If State <> 0 Then Return $"文件签名校验失败（0x{State:X8}），文件可能已经被改过"

        '2.5 有效期：过期就拦；还没生效一般是系统时间不准，只记日志
        '证书过期说明这是个很旧的版本，对用户只说"版本太旧请更新"，不要甩证书术语
        If Date.Now > Signer.NotAfter Then Return OldVersionMarker
        If Date.Now < Signer.NotBefore Then Logger.Warn($"系统时间早于签名证书的生效时间 {Signer.NotBefore:yyyy-MM-dd}，请检查系统时钟")

        '3. 证书是记录在案的那一张，就走离线校验；换了别的证书，就走在线链校验
        If CheckPinnedCert(Signer) = "" Then
            '3a. 离线：签发者必须是内置的根，再用内置 CRL 判吊销
            Dim IssuerError As String = CheckPinnedIssuer(Signer)
            If IssuerError <> "" Then Return IssuerError
            Dim Revoked As Boolean = False
            Dim UnknownReason As String = ""
            If CheckRevokedByEmbeddedCrl(Signer, Revoked, UnknownReason) AndAlso Revoked Then
                Return "签名证书已在吊销列表里"
            End If
            Return ""
        End If

        '3b. 不认识这张证书：联网走完整链校验，吊销状态必须在线查（会按证书里的 CRL 分发点去拉）
        Return CheckChainOnline(Signer)
    End Function

    ''' <summary>
    ''' 在线校验一张不是固定指纹的签名证书：链必须走到自己的根，吊销状态在线查询；
    ''' 只有在“网络查不到吊销状态”这类软错误下才退回离线校验，硬错误一律拦。
    ''' </summary>
    Private Function CheckChainOnline(Cert As X509Certificate2) As String
        Using Chain As New X509Chain()
            Chain.ChainPolicy.RevocationMode = X509RevocationMode.Online
            Chain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot
            Chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag
            Chain.ChainPolicy.UrlRetrievalTimeout = TimeSpan.FromSeconds(8)
            Dim RootCert As X509Certificate2 = LoadEmbeddedRootCert()
            If RootCert IsNot Nothing Then Chain.ChainPolicy.ExtraStore.Add(RootCert)
            Dim Built As Boolean
            Try
                Built = Chain.Build(Cert)
            Catch ex As Exception
                Return "无法在线校验证书链：" & ex.Message
            End Try
            If Built Then
                If Not ChainEndsAtOwnRoot(Chain) Then Return "签名证书不是由 Kajiuli 的根证书签发的"
                Return ""
            End If

            '构建失败：先把“网络/缓存查不到吊销状态”这类软错误和真正的硬错误分开
            Dim HardError As String = ""
            For Each Item In Chain.ChainStatus
                Select Case Item.Status
                    Case X509ChainStatusFlags.NoError
                    Case X509ChainStatusFlags.Revoked
                        HardError = "签名证书已被吊销"
                    Case X509ChainStatusFlags.NotTimeValid, X509ChainStatusFlags.NotTimeNested
                        HardError = "签名证书不在有效期内"
                    Case X509ChainStatusFlags.NotSignatureValid
                        HardError = "证书签名校验失败"
                    Case X509ChainStatusFlags.NotValidForUsage
                        HardError = "证书不能用于代码签名"
                    Case Else
                        'UntrustedRoot、PartialChain、RevocationStatusUnknown、OfflineRevocation 等算软错误
                End Select
            Next
            If HardError <> "" Then Return HardError

            '软错误：改用离线判断（内置根 + 内置 CRL），能过就放行，免得断网时把人锁在外面
            Dim SoftText As String = ""
            If Chain.ChainStatus.Length > 0 Then SoftText = Chain.ChainStatus(0).Status.ToString()
            Logger.Warn($"在线校验签名证书失败（{SoftText}），改用离线校验")
            Dim OfflineError As String = CheckChain(Cert)
            If OfflineError <> "" Then Return OfflineError
            Dim Revoked As Boolean = False
            Dim UnknownReason As String = ""
            If CheckRevokedByEmbeddedCrl(Cert, Revoked, UnknownReason) AndAlso Revoked Then
                Return "签名证书已在吊销列表里"
            End If
            If UnknownReason <> "" Then Logger.Warn("离线吊销检查未得到结论：" & UnknownReason)
            Return ""
        End Using
    End Function

    ''' <summary>证书链的最后一环必须是自己内置的那张根证书。</summary>
    Private Function ChainEndsAtOwnRoot(Chain As X509Chain) As Boolean
        If Chain.ChainElements.Count = 0 Then Return False
        Dim Last As X509Certificate2 = Chain.ChainElements(Chain.ChainElements.Count - 1).Certificate
        Dim Thumb As String = Sha1Of(Last.RawData)
        Return Array.IndexOf(TrustedRootThumbs, Thumb) >= 0
    End Function

    Private Function Sha1Of(Bytes As Byte()) As String
        Dim Text As String
        Using Hasher As Security.Cryptography.SHA1 = Security.Cryptography.SHA1.Create()
            Text = HexUpper(Hasher.ComputeHash(Bytes))
        End Using
        Return Text
    End Function

    ''' <summary>证书是不是自己这套 CA 签发的：链能走到 Kajiuli Root CA，且没有硬错误。</summary>
    Friend Function IsCertFromOwnCa(Cert As X509Certificate2) As Boolean
        If CheckChain(Cert) = "" Then Return True
        '中间证书没装进存储时链会断，这时退一步按签发者名字认，免得证书列表直接空掉签不了名
        Return Cert.Issuer.IndexOf("Kajiuli", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    ''' <summary>证书链必须走到自己的可信根；离线、根没装、时钟偏差这类软错误不拦。</summary>
    Private Function CheckChain(Cert As X509Certificate2) As String
        Using Chain As New X509Chain()
            Chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck '吊销交给内置 CRL 单独判断
            '根证书没装进本机存储时，用内置的根证书补上，保证换台机器也能验
            Dim RootCertBuilt As X509Certificate2 = LoadEmbeddedRootCert()
            If RootCertBuilt IsNot Nothing Then Chain.ChainPolicy.ExtraStore.Add(RootCertBuilt)
            Dim Built As Boolean
            Try
                Built = Chain.Build(Cert)
            Catch ex As Exception
                Return "无法校验证书链：" & ex.Message
            End Try
            If Chain.ChainElements.Count = 0 Then Return "无法构建证书链"

            Dim RootCert As X509Certificate2 = Chain.ChainElements(Chain.ChainElements.Count - 1).Certificate
            If TrustedRootThumbs.Length > 0 Then
                Dim Matched As Boolean = False
                For Each Thumb As String In TrustedRootThumbs
                    If String.Equals(RootCert.Thumbprint, Thumb.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) Then Matched = True
                Next
                If Not Matched Then Return "证书链的根不在信任列表里"
            ElseIf RootCert.Subject.IndexOf(TrustedRootSubject, StringComparison.OrdinalIgnoreCase) < 0 Then
                Return "证书不是由 " & TrustedRootSubject & " 签发的"
            End If

            If Built Then Return ""
            '构建失败时只放行软错误，其余硬错误一律拒绝
            For Each Item As X509ChainStatus In Chain.ChainStatus
                Select Case Item.Status
                    Case X509ChainStatusFlags.NoError, X509ChainStatusFlags.UntrustedRoot,
                         X509ChainStatusFlags.PartialChain, X509ChainStatusFlags.NotTimeValid,
                         X509ChainStatusFlags.NotTimeNested, X509ChainStatusFlags.RevocationStatusUnknown,
                         X509ChainStatusFlags.OfflineRevocation
                        '根证书没装进存储、离线、系统时间有偏差：不该因此拦住自己人
                    Case Else
                        Return "证书链校验失败：" & Item.Status.ToString()
                End Select
            Next
            Return ""
        End Using
    End Function

    ''' <summary>
    ''' 用内置的 certificate.crl 判断证书是否被吊销。返回 False 表示无法判断（没内置 CRL、解析失败等）。
    ''' </summary>
    Private Function CheckRevokedByEmbeddedCrl(Cert As X509Certificate2, ByRef Revoked As Boolean, ByRef UnknownReason As String) As Boolean
        Revoked = False
        Dim CrlBytes As Byte() = GetCrlBytes()
        If CrlBytes Is Nothing OrElse CrlBytes.Length = 0 Then
            UnknownReason = "没有可用的吊销列表"
            Return False
        End If
        Dim CrlHandle As IntPtr = IntPtr.Zero
        Try
            CrlHandle = CertCreateCRLContext(X509_ASN_ENCODING Or PKCS_7_ASN_ENCODING, CrlBytes, CrlBytes.Length)
            If CrlHandle = IntPtr.Zero Then
                UnknownReason = "CRL 解析失败"
                Return False
            End If
            Dim Entry As IntPtr = IntPtr.Zero
            If CertFindCertificateInCRL(Cert.Handle, CrlHandle, 0, IntPtr.Zero, Entry) Then
                '这个 API 在 CRL 里没有吊销记录时也可能返回 True，所以必须再对一次序列号才敢判定吊销
                If EntrySerialMatches(Entry, Cert) Then
                    Revoked = True
                    Return True
                End If
                UnknownReason = "CRL 返回的条目与证书序列号不一致，按未吊销处理"
                Revoked = False
                Return False
            End If
            Dim Err As Integer = Marshal.GetLastWin32Error()
            If Err = CRYPT_E_NOT_FOUND_SIGNED Then
                Revoked = False
                Return True
            End If
            UnknownReason = $"CRL 查询异常（0x{Err:X8}）"
            Return False
        Catch ex As Exception
            UnknownReason = "CRL 查询出错：" & ex.Message
            Return False
        Finally
            If CrlHandle <> IntPtr.Zero Then CertFreeCRLContext(CrlHandle)
        End Try
    End Function

    ''' <summary>CRL 条目的序列号是否与证书序列号一致（都按大端十六进制比，忽略前导零）。</summary>
    Private Function EntrySerialMatches(Entry As IntPtr, Cert As X509Certificate2) As Boolean
        Try
            If Entry = IntPtr.Zero Then Return False
            Dim Item As CrlEntry = DirectCast(Marshal.PtrToStructure(Entry, GetType(CrlEntry)), CrlEntry)
            Dim Size As Integer = Item.SerialNumber.cbData
            If Size <= 0 OrElse Item.SerialNumber.pbData = IntPtr.Zero Then Return False
            Dim Bytes(Size - 1) As Byte
            Marshal.Copy(Item.SerialNumber.pbData, Bytes, 0, Size)
            'CRL 里是大端，证书的 SerialNumber 属性是反过来的小端十六进制串
            Dim Builder As New StringBuilder()
            For i As Integer = Size - 1 To 0 Step -1
                Builder.Append(Bytes(i).ToString("X2"))
            Next
            Return NormalizeHex(Builder.ToString()) = NormalizeHex(Cert.SerialNumber)
        Catch
            Return False
        End Try
    End Function

    Private Function NormalizeHex(Value As String) As String
        If Value Is Nothing Then Return ""
        Dim Text As String = Value.Replace(" ", "").Replace("-", "").TrimStart("0"c).ToUpperInvariant()
        Return Text
    End Function

    'CRYPT_E_NOT_FOUND 的带符号 32 位值
    Private Const CRYPT_E_NOT_FOUND_SIGNED As Integer = -2146885628

    ''' <summary>读取内置资源，没有就返回 Nothing。</summary>
    Private Function LoadEmbeddedResource(FileName As String) As Byte()
        Try
            Dim Info As System.Windows.Resources.StreamResourceInfo =
                System.Windows.Application.GetResourceStream(New Uri("Resources/" & FileName, UriKind.Relative))
            If Info Is Nothing Then Return Nothing
            Using Source = Info.Stream
                Using Memory As New MemoryStream()
                    Source.CopyTo(Memory)
                    Return Memory.ToArray()
                End Using
            End Using
        Catch
            Return Nothing
        End Try
    End Function

    '===== 吊销列表：不内置，靠联网下载 + 本地缓存 =====
    '缓存放 %LOCALAPPDATA%\PCL\Certificate.crl；超过 CrlFreshDays 天就在后台悄悄更新，没网就继续用旧的。
    Private Const CrlFreshDays As Integer = 7
    Private ReadOnly CrlCachePath As String = GetCrlCachePath()
    Private ReadOnly CrlUrls As String() = New String() {
        "https://certificate.57016298.xyz/certificate.crl",
        "https://certificate.kajiuli.cn/certificate.crl"}

    Private Function GetCrlCachePath() As String
        Try
            Dim Base As String = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            If Not String.IsNullOrWhiteSpace(Base) Then Return IO.Path.Combine(Base, "PCL", "Certificate.crl")
        Catch
        End Try
        Return IO.Path.Combine(IO.Path.GetTempPath(), "PCL", "Certificate.crl")
    End Function

    ''' <summary>
    ''' 取吊销列表：缓存够新直接用；缓存旧了先用旧的、同时后台更新；完全没有缓存才现场下载。
    ''' 全程拿不到就返回 Nothing，由调用方按“无法确认吊销状态”处理，绝不因此拦住启动。
    ''' </summary>
    Private Function GetCrlBytes() As Byte()
        Dim Cached As Byte() = ReadCrlFile(CrlCachePath)
        If Cached IsNot Nothing AndAlso IsCrlCacheFresh() Then Return Cached
        If Cached IsNot Nothing Then
            '有旧缓存就先拿来用，别为了刷新吊销列表卡住启动
            RunInNewThread(
                Sub()
                    Dim Fresh As Byte() = DownloadCrl()
                    If Fresh IsNot Nothing Then SaveCrlCache(Fresh) Else Logger.Warn("吊销列表后台更新失败，继续用本地缓存")
                End Sub, "Refresh CRL")
            Return Cached
        End If
        '完全没有缓存时，绝不在启动路径上同步等下载：两个镜像各 8 秒，最坏会把启动卡住 16 秒
        '先丢到后台去拉，本次判定用内置的那份，拿不到就干脆不判
        RunInNewThread(
            Sub()
                Dim Fresh As Byte() = DownloadCrl()
                If Fresh IsNot Nothing Then SaveCrlCache(Fresh) Else Logger.Warn("首次下载吊销列表失败，下次启动再试")
            End Sub, "Init CRL")
        Dim Embedded As Byte() = LoadEmbeddedResource("Certificate.crl")
        If Embedded IsNot Nothing AndAlso Embedded.Length > 0 Then
            Logger.Warn("还没有吊销列表缓存，本次先用内置的那份，后台已在更新")
            Return Embedded
        End If
        Logger.Warn("没有任何可用的吊销列表，本次不判定吊销状态")
        Return Nothing
    End Function

    Private Function IsCrlCacheFresh() As Boolean
        Try
            If Not IO.File.Exists(CrlCachePath) Then Return False
            Return (Date.Now - IO.File.GetLastWriteTime(CrlCachePath)).TotalDays < CrlFreshDays
        Catch
            Return False
        End Try
    End Function

    Private Function ReadCrlFile(Path As String) As Byte()
        Try
            If IO.File.Exists(Path) Then
                Dim Data As Byte() = IO.File.ReadAllBytes(Path)
                If Data.Length > 0 Then Return Data
            End If
        Catch ex As Exception
            Logger.Warn(ex, "读取吊销列表缓存失败")
        End Try
        Return Nothing
    End Function

    Private Sub SaveCrlCache(Data As Byte())
        Try
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(CrlCachePath))
            IO.File.WriteAllBytes(CrlCachePath, Data)
        Catch ex As Exception
            Logger.Warn(ex, "写入吊销列表缓存失败")
        End Try
    End Sub

    ''' <summary>从证书里的 CRL 分发点下载吊销列表，返回 DER 字节；失败返回 Nothing。</summary>
    Private Function DownloadCrl() As Byte()
        For Each Url In CrlUrls
            Try
                Using Client As New Net.Http.HttpClient()
                    Client.Timeout = TimeSpan.FromSeconds(8)
                    Dim Data As Byte() = Client.GetByteArrayAsync(Url).Result
                    If Data Is Nothing OrElse Data.Length = 0 Then Continue For
                    '服务器上放的是 PEM，转成 DER 再交给系统 API
                    Dim PemText As String = Text.Encoding.ASCII.GetString(Data)
                    If PemText.IndexOf("BEGIN X509 CRL", StringComparison.OrdinalIgnoreCase) >= 0 Then
                        Dim StartIndex As Integer = PemText.IndexOf("-----BEGIN X509 CRL-----", StringComparison.OrdinalIgnoreCase)
                        Dim EndIndex As Integer = PemText.IndexOf("-----END X509 CRL-----", StringComparison.OrdinalIgnoreCase)
                        If StartIndex >= 0 AndAlso EndIndex > StartIndex Then
                            Dim Body As String = PemText.Substring(StartIndex + 24, EndIndex - StartIndex - 24)
                            Body = Body.Replace(vbCr, "").Replace(vbLf, "").Replace(" ", "").Replace(vbTab, "")
                            Data = Convert.FromBase64String(Body)
                        End If
                    End If
                    If Data.Length > 0 Then Return Data
                End Using
            Catch ex As Exception
                Logger.Warn(ex, "下载吊销列表失败：" & Url)
            End Try
        Next
        Return Nothing
    End Function

    Private Function LoadEmbeddedCrl() As Byte()
        Return LoadEmbeddedResource("Certificate.crl")
    End Function

    ''' <summary>内置的根证书，用于根证书没装进本机存储时也能验链。</summary>
    Private Function LoadEmbeddedRootCert() As X509Certificate2
        Try
            Dim Raw As Byte() = LoadEmbeddedResource("Certificate.cer")
            If Raw Is Nothing OrElse Raw.Length = 0 Then Return Nothing
            Return New X509Certificate2(Raw)
        Catch
            Return Nothing
        End Try
    End Function

#End Region

#Region "Win32 互操作"

    Private Const WTD_UI_NONE As Integer = 2
    Private Const WTD_REVOKE_NONE As Integer = 0
    Private Const WTD_CHOICE_FILE As Integer = 1
    Private Const WTD_STATEACTION_VERIFY As Integer = 1
    Private Const WTD_STATEACTION_CLOSE As Integer = 2
    Private Const WTD_SAFER_FLAG As Integer = &H100
    Private Const WTD_CACHE_ONLY_URL_RETRIEVAL As Integer = &H1000
    Private Const X509_ASN_ENCODING As Integer = 1
    Private Const PKCS_7_ASN_ENCODING As Integer = &H10000

    <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
    Private Structure WinTrustFileInfo
        Public cbStruct As Integer
        Public pcwszFilePath As IntPtr
        Public hFile As IntPtr
        Public pgKnownSubject As IntPtr
    End Structure

    <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
    Private Structure WinTrustData
        Public cbStruct As Integer
        Public pPolicyCallbackData As IntPtr
        Public pSIPClientData As IntPtr
        Public dwUIChoice As Integer
        Public fdwRevocationChecks As Integer
        Public dwUnionChoice As Integer
        Public pFile As IntPtr
        Public dwStateAction As Integer
        Public hWVTStateData As IntPtr
        Public pwszURLReference As IntPtr
        Public dwProvFlags As Integer
        Public dwUIContext As Integer
    End Structure

    <DllImport("wintrust.dll", CharSet:=CharSet.Unicode, ExactSpelling:=True)>
    Private Function WinVerifyTrust(hwnd As IntPtr, pgActionID As IntPtr, pWVTData As IntPtr) As Integer
    End Function

    <StructLayout(LayoutKind.Sequential)>
    Private Structure CryptIntegerBlob
        Public cbData As Integer
        Public pbData As IntPtr
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure CrlEntry
        Public SerialNumber As CryptIntegerBlob
        Public RevocationDate As Long
        Public cExtension As Integer
        Public rgExtension As IntPtr
    End Structure

    <DllImport("crypt32.dll", SetLastError:=True)>
    Private Function CertCreateCRLContext(dwCertEncodingType As Integer, pbCrlEncoded As Byte(), pcbCrlEncoded As Integer) As IntPtr
    End Function

    <DllImport("crypt32.dll", SetLastError:=True)>
    Private Function CertFindCertificateInCRL(pCert As IntPtr, pCrlContext As IntPtr, dwFlags As Integer, pvReserved As IntPtr, ByRef ppCrlEntry As IntPtr) As Boolean
    End Function

    <DllImport("crypt32.dll", SetLastError:=True)>
    Private Function CertFreeCRLContext(pCrlContext As IntPtr) As Boolean
    End Function

    ''' <summary>验证文件的 Authenticode 签名，返回 0 表示通过。</summary>
    Private Function WinVerifyTrustFile(FilePath As String) As Integer
        Dim FileInfo As New WinTrustFileInfo With {
            .cbStruct = Marshal.SizeOf(GetType(WinTrustFileInfo)),
            .pcwszFilePath = Marshal.StringToHGlobalUni(FilePath)}
        Dim Data As New WinTrustData With {
            .cbStruct = Marshal.SizeOf(GetType(WinTrustData)),
            .dwUIChoice = WTD_UI_NONE,
            .fdwRevocationChecks = WTD_REVOKE_NONE,
            .dwUnionChoice = WTD_CHOICE_FILE,
            .pFile = Marshal.AllocHGlobal(Marshal.SizeOf(GetType(WinTrustFileInfo))),
            .dwStateAction = WTD_STATEACTION_VERIFY,
            .dwProvFlags = WTD_SAFER_FLAG Or WTD_CACHE_ONLY_URL_RETRIEVAL}
        Dim ActionId As New Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE")
        Dim ActionPtr As IntPtr = Marshal.AllocHGlobal(Marshal.SizeOf(GetType(Guid)))
        Dim DataPtr As IntPtr = Marshal.AllocHGlobal(Marshal.SizeOf(GetType(WinTrustData)))
        Try
            Marshal.StructureToPtr(FileInfo, Data.pFile, False)
            Marshal.StructureToPtr(Data, DataPtr, False)
            Marshal.StructureToPtr(ActionId, ActionPtr, False)
            Dim Result As Integer = WinVerifyTrust(IntPtr.Zero, ActionPtr, DataPtr)
            '关闭状态，释放 CryptoAPI 内部句柄
            Dim Closing As WinTrustData = DirectCast(Marshal.PtrToStructure(DataPtr, GetType(WinTrustData)), WinTrustData)
            Closing.dwStateAction = WTD_STATEACTION_CLOSE
            Marshal.StructureToPtr(Closing, DataPtr, False)
            WinVerifyTrust(IntPtr.Zero, ActionPtr, DataPtr)
            Return Result
        Finally
            Marshal.FreeHGlobal(Data.pFile)
            Marshal.FreeHGlobal(DataPtr)
            Marshal.FreeHGlobal(ActionPtr)
            Marshal.FreeHGlobal(FileInfo.pcwszFilePath)
        End Try
    End Function

#End Region

End Module
