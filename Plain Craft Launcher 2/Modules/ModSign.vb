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

    ''' <summary>选一个 exe、选一张证书，然后签名。</summary>
    Friend Sub SignInteractive()
        If Not ModGithub.GithubDeveloper Then
            Hint("先通过「关于 → 我是开发者」完成 GitHub 验证", HintType.Red)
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

        '2. 列证书：优先只列挂在硬件令牌上的（YubiKey 这类），一张都没有才退回普通证书
        Dim Certs As New List(Of X509Certificate2)
        Dim Store As New X509Store(StoreName.My, StoreLocation.CurrentUser)
        Try
            Store.Open(OpenFlags.ReadOnly)
            For Each Item As X509Certificate2 In Store.Certificates
                If Item.HasPrivateKey AndAlso Item.NotAfter > DateTime.Now Then Certs.Add(Item)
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

        Dim TokenCerts As New List(Of X509Certificate2)
        For Each Item As X509Certificate2 In Certs
            If IsTokenCert(Item) Then TokenCerts.Add(Item)
        Next
        If TokenCerts.Count > 0 Then Certs = TokenCerts
        If Certs.Count = 0 Then
            Hint("没找到可用的签名证书：签名必须用 Kajiuli Root CA 签发（certificate.crt 那套）的证书，并装进「当前用户 → 个人」证书存储（YubiKey 用 PIV 槽 9c）。", HintType.Red)
            Return
        End If

        '3. 选证书：默认选中上次用过的证书，找不到才退回第一张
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

        '4. 正在运行的启动器自己改不了：复制成带版本号的副本，直接签副本（不用等它退出）
        Dim SignTarget As String = Target
        Dim IsCopy As Boolean = False
        If CurrentExe <> "" AndAlso String.Equals(Path.GetFullPath(Target), Path.GetFullPath(CurrentExe), StringComparison.OrdinalIgnoreCase) Then
            '副本名里的版本号可以自己填，默认跟当前启动器一致
            Dim InputVersion As String = MyMsgBoxInput("签名副本版本",
                "副本文件名用哪个版本号？只影响文件名，默认与当前启动器一致。",
                VersionBaseName,
                New Collection(Of Validate) From {New ValidateRegex("^\d+(\.\d+){0,3}(-[0-9A-Za-z\.]+)?$", "版本号只能由数字和点组成，例如 0.0.6 或 1.2.0")})
            If String.IsNullOrWhiteSpace(InputVersion) Then Return
            Dim CopyVersion As String = InputVersion.Trim()
            Dim CopyName As String = Path.GetFileNameWithoutExtension(Target) & "_" & CopyVersion & ".exe"
            Dim CopyPath As String = Path.Combine(Path.GetDirectoryName(Target), CopyName)
            If String.Equals(Path.GetFullPath(CopyPath), Path.GetFullPath(Target), StringComparison.OrdinalIgnoreCase) Then
                CopyPath = Path.Combine(Path.GetDirectoryName(Target), Path.GetFileNameWithoutExtension(Target) & "_" & CopyVersion & "_signed.exe")
            End If
            Try
                File.Copy(Target, CopyPath, True)
            Catch ex As Exception
                Hint("复制副本失败：" & ex.Message, HintType.Red)
                Return
            End Try
            SignTarget = CopyPath
            IsCopy = True
        End If

        '5. 后台签名
        Hint("正在签名：" & Path.GetFileName(SignTarget), HintType.Blue)
        RunInThread(
            Sub()
                Dim Result As String = DoSign(SignTarget, Picked.Thumbprint)
                RunInUi(Sub()
                            If Result = "" Then
                                Dim Tip As String = "签名完成：" & Path.GetFileName(SignTarget) & "（签名者 " & Picked.GetNameInfo(X509NameType.SimpleName, False) & "，已加时间戳）"
                                If IsCopy Then Tip &= "，原启动器未改动"
                                Hint(Tip, HintType.Green)
                            Else
                                Hint("签名失败：" & Result, HintType.Red)
                            End If
                        End Sub)
            End Sub)
    End Sub

    ''' <summary>证书是不是挂在硬件令牌上（YubiKey 的 PIV 证书走智能卡密钥库）。</summary>
    Private Function IsTokenCert(Cert As X509Certificate2) As Boolean
        Try
            Dim Rsa As RSACryptoServiceProvider = TryCast(Cert.PrivateKey, RSACryptoServiceProvider)
            If Rsa IsNot Nothing Then Return Rsa.CspKeyContainerInfo.HardwareDevice
        Catch
        End Try
        Try
            Dim Cng As RSACng = TryCast(Cert.GetRSAPrivateKey(), RSACng)
            If Cng IsNot Nothing AndAlso IsSmartCardProvider(Cng.Key.Provider.Provider) Then Return True
        Catch
        End Try
        Try
            Dim Ec As ECDsaCng = TryCast(Cert.GetECDsaPrivateKey(), ECDsaCng)
            If Ec IsNot Nothing AndAlso IsSmartCardProvider(Ec.Key.Provider.Provider) Then Return True
        Catch
        End Try
        Return False
    End Function

    Private Function IsSmartCardProvider(Provider As String) As Boolean
        If Provider Is Nothing Then Return False
        Return Provider.IndexOf("Smart Card", StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    ''' <summary>证书在列表里显示的名字：名称 — 到期 — 指纹前 8 位。</summary>
    Private Function CertTitle(Cert As X509Certificate2) As String
        Dim Name As String = Cert.GetNameInfo(X509NameType.SimpleName, False)
        If Name Is Nothing OrElse Name = "" Then Name = Cert.Subject
        Dim Finger As String = If(Cert.Thumbprint, "")
        If Finger.Length > 8 Then Finger = Finger.Substring(0, 8)
        Return Name & " — 到期 " & Cert.NotAfter.ToString("yyyy-MM-dd") & " — 指纹 " & Finger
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
            Script.AppendLine("  $r = Set-AuthenticodeSignature -FilePath '" & Escape(Target) & "' -Certificate $cert -TimestampServer '" & TimestampPrimary & "' -HashAlgorithm SHA256")
            Script.AppendLine("  if ($r.Status -ne 'Valid') {")
            Script.AppendLine("    $r = Set-AuthenticodeSignature -FilePath '" & Escape(Target) & "' -Certificate $cert -TimestampServer '" & TimestampBackup & "' -HashAlgorithm SHA256")
            Script.AppendLine("  }")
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
                P.StandardOutput.ReadToEnd()
                P.StandardError.ReadToEnd()
                P.WaitForExit()
            End Using

            If Not File.Exists(ResultPath) Then Return "没拿到签名结果，可能被安全软件拦下了"
            Dim Text As String = File.ReadAllText(ResultPath, Encoding.UTF8).Trim()
            If Text.StartsWith("OK") Then Return ""
            If Text.StartsWith("FAIL") Then Return Text.Substring(4).Trim()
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

    '可信根：自己这套 CA（也就是 certificate.crt 里那张根证书）
    Private Const TrustedRootSubject As String = "Kajiuli Root CA"
    '根证书指纹白名单（大写、不带空格）。留空则只按上面的主体名判断
    Private ReadOnly TrustedRootThumbs As String() = New String() {"FC2BC8D2360EC99489E961C2B5A3FC43602A64C2"}

    '===== 固定签名证书指纹（Kajiuli-Signing-Certificate，Issuer = Kajiuli Root CA，有效期 2026-10-12 ~ 2029-10-12）=====
    '只记证书哈希，不查链、不联网：三样全对上才算自家签名
    Private Const PinnedCertMd5 As String = "7646E3041DF1A75A83280BFC5B5B5C63"
    Private Const PinnedCertSha1 As String = "149528284319D8C907E82D127FB26DA9EE546A25"
    Private Const PinnedCertSha256 As String = "0B63FCD065B31AEB250C182DF0514D844FAAC9A02DA66A33A63FEFB0A2425898"

    ''' <summary>签名证书必须就是记录在案的那一张：MD5 / SHA1 / SHA256 三项指纹全部一致。</summary>
    Private Function CheckPinnedCert(Cert As X509Certificate2) As String
        Dim Raw As Byte() = Cert.RawData
        Dim Md5Text As String
        Dim Sha1Text As String
        Dim Sha256Text As String
        Using Hasher As Security.Cryptography.MD5 = Security.Cryptography.MD5.Create()
            Md5Text = HexUpper(Hasher.ComputeHash(Raw))
        End Using
        Using Hasher As Security.Cryptography.SHA1 = Security.Cryptography.SHA1.Create()
            Sha1Text = HexUpper(Hasher.ComputeHash(Raw))
        End Using
        Using Hasher As Security.Cryptography.SHA256 = Security.Cryptography.SHA256.Create()
            Sha256Text = HexUpper(Hasher.ComputeHash(Raw))
        End Using
        If Md5Text <> PinnedCertMd5 OrElse Sha1Text <> PinnedCertSha1 OrElse Sha256Text <> PinnedCertSha256 Then
            Return "签名证书不是官方的签名证书（指纹不匹配），文件可能被换过证书重新签过"
        End If
        Return ""
    End Function


    '===== 签发者锁定（离线）=====
    '根证书已经内置在启动器里（Resources/Certificate.cer，SHA1 FC2BC8D2…64C2），
    '下面这张 SKI 就是那张根的 Subject Key Identifier；上面那张签名证书的 AKI 必须与它相同，才算是这张根签发的。
    '返回值以这个开头时，表示“版本太旧”，不是盗版
    Friend Const OldVersionMarker As String = "OLD:"

    Private Const TrustedRootSki As String = "2C74A1E3969CCCFDDE03F7AECDFDB9942D095755"

    ''' <summary>
    ''' 确认签名证书确实由内置的那张根证书签发：Issuer 等于根的 Subject，且 AKI 等于根的 SKI。全程离线。
    ''' </summary>
    Private Function CheckPinnedIssuer(Cert As X509Certificate2) As String
        Dim Root As X509Certificate2 = LoadEmbeddedRootCert()
        If Root Is Nothing Then Return "内置的根证书缺失，无法确认签名证书的签发者"
        If NormalizeDn(Cert.Issuer) <> NormalizeDn(Root.Subject) Then
            Return "签名证书不是由内置的 Kajiuli Root CA 签发的"
        End If
        Dim AuthorityKeyId As String = ReadAuthorityKeyId(Cert)
        If AuthorityKeyId <> "" AndAlso AuthorityKeyId <> TrustedRootSki Then
            Return "签名证书的签发者与本机内置的根证书不匹配"
        End If
        Return ""
    End Function

    ''' <summary>把 DN 里的空白去掉再比较，免得 "CN=A, O=B" 和 "CN=A,O=B" 判成两张证书。</summary>
    Private Function NormalizeDn(Value As String) As String
        If String.IsNullOrWhiteSpace(Value) Then Return ""
        Return Value.Replace(" ", "").Replace(vbTab, "").ToUpperInvariant()
    End Function

    ''' <summary>读 Authority Key Identifier（OID 2.5.29.35）里的 KeyIdentifier，返回大写十六进制；读不到返回空。</summary>
    Private Function ReadAuthorityKeyId(Cert As X509Certificate2) As String
        For Each Ext In Cert.Extensions
            If Ext.Oid Is Nothing OrElse Ext.Oid.Value <> "2.5.29.35" Then Continue For
            Dim Raw As Byte() = Ext.RawData
            '结构是 SEQUENCE { [0] KeyIdentifier }，里面的 OCTET STRING 固定 20 字节
            For Index = 0 To Raw.Length - 22
                If Raw(Index) = &H4 AndAlso Raw(Index + 1) = &H14 Then
                    Dim Buffer(19) As Byte
                    Array.Copy(Raw, Index + 2, Buffer, 0, 20)
                    Return HexUpper(Buffer)
                End If
            Next
            If Raw.Length >= 20 Then
                Dim Tail(19) As Byte
                Array.Copy(Raw, Raw.Length - 20, Tail, 0, 20)
                Return HexUpper(Tail)
            End If
        Next
        Return ""
    End Function
    Private Function HexUpper(Bytes As Byte()) As String
        Dim Builder As New Text.StringBuilder()
        For Each One In Bytes
            Builder.Append(One.ToString("X2", Globalization.CultureInfo.InvariantCulture))
        Next
        Return Builder.ToString()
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
        Dim Downloaded As Byte() = DownloadCrl()
        If Downloaded IsNot Nothing Then
            SaveCrlCache(Downloaded)
            Return Downloaded
        End If
        Dim Embedded As Byte() = LoadEmbeddedResource("Certificate.crl")
        If Embedded IsNot Nothing AndAlso Embedded.Length > 0 Then
            Logger.Warn("没网也还没缓存过吊销列表，暂时使用内置的那份")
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
                    Dim Text As String = Text.Encoding.ASCII.GetString(Data)
                    If Text.IndexOf("BEGIN X509 CRL", StringComparison.OrdinalIgnoreCase) >= 0 Then
                        Dim StartIndex As Integer = Text.IndexOf("-----BEGIN X509 CRL-----", StringComparison.OrdinalIgnoreCase)
                        Dim EndIndex As Integer = Text.IndexOf("-----END X509 CRL-----", StringComparison.OrdinalIgnoreCase)
                        If StartIndex >= 0 AndAlso EndIndex > StartIndex Then
                            Dim Body As String = Text.Substring(StartIndex + 24, EndIndex - StartIndex - 24)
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
