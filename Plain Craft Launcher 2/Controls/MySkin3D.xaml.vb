Imports System.Windows.Media.Media3D

''' <summary>
''' 以 3D 方式渲染玩家皮肤，并播放走路的摆臂摆腿动画。
''' </summary>
Public Class MySkin3D

    '模型尺寸以皮肤像素为单位，整体高 32 像素
    Private Const Bulge As Double = 0.35 '叠加层外扩量，避免与原模型穿插

    Private _Loader As LoaderTask(Of (String, String), String)
    Private SkinBitmap As MyBitmap
    Private RootGroup As New Model3DGroup
    Private YawGroup As New Model3DGroup
    Private BodyGroup As New Model3DGroup
    Private R_ArmGroup As New Model3DGroup
    Private L_ArmGroup As New Model3DGroup
    Private R_LegGroup As New Model3DGroup
    Private L_LegGroup As New Model3DGroup
    Private R_ArmRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private L_ArmRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private R_LegRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)
    Private L_LegRotation As New AxisAngleRotation3D(New Vector3D(1, 0, 0), 0)

    Private Phase As Double = -Math.PI / 2
    Private LastTick As Integer = 0
    Private IsWalking As Boolean = False

    Public Sub New()
        InitializeComponent()
        '光照
        Dim Lights As New Model3DGroup
        Lights.Children.Add(New AmbientLight(Color.FromRgb(&HB8, &HB8, &HC0)))
        Lights.Children.Add(New DirectionalLight(Color.FromRgb(&H60, &H60, &H60), New Vector3D(-0.35, -0.6, -1)))
        RootGroup.Children.Add(Lights)
        '四肢的旋转支点
        Dim RArmTransform As New Transform3DGroup
        RArmTransform.Children.Add(New RotateTransform3D(R_ArmRotation, 0, 24, 0))
        R_ArmGroup.Transform = RArmTransform
        Dim LArmTransform As New Transform3DGroup
        LArmTransform.Children.Add(New RotateTransform3D(L_ArmRotation, 0, 24, 0))
        L_ArmGroup.Transform = LArmTransform
        Dim RLegTransform As New Transform3DGroup
        RLegTransform.Children.Add(New RotateTransform3D(R_LegRotation, 0, 12, 0))
        R_LegGroup.Transform = RLegTransform
        Dim LLegTransform As New Transform3DGroup
        LLegTransform.Children.Add(New RotateTransform3D(L_LegRotation, 0, 12, 0))
        L_LegGroup.Transform = LLegTransform
        YawGroup.Children.Add(BodyGroup)
        YawGroup.Children.Add(R_ArmGroup)
        YawGroup.Children.Add(L_ArmGroup)
        YawGroup.Children.Add(R_LegGroup)
        YawGroup.Children.Add(L_LegGroup)
        '略微侧转，避免完全正对镜头
        YawGroup.Transform = New RotateTransform3D(New AxisAngleRotation3D(New Vector3D(0, 1, 0), -24), 0, 16, 0)
        RootGroup.Children.Add(YawGroup)
        Dim Model As New ModelVisual3D With {.Content = RootGroup}
        View.Children.Add(Model)
        '相机
        View.Camera = New PerspectiveCamera With {
            .FieldOfView = 32,
            .Position = New Point3D(0, 16, 50),
            .LookDirection = New Vector3D(0, 0, -50),
            .UpDirection = New Vector3D(0, 1, 0),
            .NearPlaneDistance = 5,
            .FarPlaneDistance = 400
        }
        AddHandler CompositionTarget.Rendering, AddressOf OnRendering
    End Sub

    ''' <summary>
    ''' 皮肤加载器。加载完成后自动建模。
    ''' </summary>
    Public Sub SetLoader(Source As LoaderTask(Of (String, String), String))
        If Source Is Nothing Then Return
        _Loader = Source
        AddHandler _Loader.OnStateChangedThread, AddressOf LoaderStateChanged
        If _Loader.State = LoadState.Finished Then RunInUi(Sub() Load())
    End Sub

    Private Sub LoaderStateChanged(Target As LoaderBase, NewState As LoadState, OldState As LoadState)
        If NewState = LoadState.Finished Then RunInUi(Sub() Load())
    End Sub

    ''' <summary>
    ''' 直接从图片地址载入皮肤。
    ''' </summary>
    Public Sub LoadFromAddress(Address As String)
        Try
            If String.IsNullOrWhiteSpace(Address) Then Return
            SkinBitmap = New MyBitmap(Address)
            Build()
        Catch ex As Exception
            Logger.Warn(ex, "3D 皮肤载入失败")
        End Try
    End Sub

    ''' <summary>
    ''' 按当前加载器的输出建模。loader 完成或页面刷新显示时调用。
    ''' </summary>
    Public Sub Load()
        If _Loader Is Nothing Then Return
        If _Loader.State <> LoadState.Finished Then Return
        LoadFromAddress(_Loader.Output)
    End Sub

#Region "建模"

    Private Sub Build()
        If SkinBitmap Is Nothing OrElse SkinBitmap.Pic Is Nothing Then Return
        BodyGroup.Children.Clear()
        R_ArmGroup.Children.Clear()
        L_ArmGroup.Children.Clear()
        R_LegGroup.Children.Clear()
        L_LegGroup.Children.Clear()

        Dim Brush As Brush = New ImageBrush(CType(SkinBitmap, ImageSource)) With {
            .ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
            .Viewbox = New Rect(0, 0, 1, 1),
            .Stretch = Stretch.Fill,
            .TileMode = TileMode.None
        }
        Dim TexW As Double = SkinBitmap.Pic.Width
        Dim TexH As Double = SkinBitmap.Pic.Height
        Dim IsSlim As Boolean = IsSlimSkin()

        '头（含帽子层）
        AddBox(BodyGroup, Brush, TexW, TexH, 8, 8, 8, 0, 24, 0,
               Face(8, 8, 8, 8), Face(24, 8, 8, 8), Face(0, 8, 8, 8), Face(16, 8, 8, 8),
               Face(8, 0, 8, 8), Face(16, 0, 8, 8))
        AddBox(BodyGroup, Brush, TexW, TexH, 8 + Bulge, 8 + Bulge, 8 + Bulge, 0, 24 - Bulge / 2, 0,
               Face(8, 40, 8, 8), Face(24, 40, 8, 8), Face(0, 40, 8, 8), Face(16, 40, 8, 8),
               Face(8, 32, 8, 8), Face(16, 32, 8, 8))

        '身体（含外套层）
        AddBox(BodyGroup, Brush, TexW, TexH, 8, 12, 4, 0, 12, 0,
               Face(20, 20, 8, 12), Face(32, 20, 8, 12), Face(16, 20, 4, 12), Face(28, 20, 4, 12),
               Face(20, 16, 8, 4), Face(28, 16, 8, 4))
        AddBox(BodyGroup, Brush, TexW, TexH, 8 + Bulge, 12 + Bulge, 4 + Bulge, 0, 12 - Bulge / 2, 0,
               Face(20, 36, 8, 12), Face(32, 36, 8, 12), Face(16, 36, 4, 12), Face(28, 36, 4, 12),
               Face(20, 32, 8, 4), Face(28, 32, 8, 4))

        '右臂（玩家右手，画面左侧）
        Dim ArmW As Double = If(IsSlim, 3, 4)
        Dim ArmCX As Double = -(4 + ArmW / 2)
        If IsSlim Then
            AddBox(R_ArmGroup, Brush, TexW, TexH, 3, 12, 4, ArmCX, 12, 0,
                   Face(44, 20, 3, 12), Face(51, 20, 3, 12), Face(40, 20, 4, 12), Face(47, 20, 4, 12),
                   Face(44, 16, 3, 4), Face(47, 16, 3, 4))
            AddBox(R_ArmGroup, Brush, TexW, TexH, 3 + Bulge, 12 + Bulge, 4 + Bulge, ArmCX, 12 - Bulge / 2, 0,
                   Face(44, 36, 3, 12), Face(51, 36, 3, 12), Face(40, 36, 4, 12), Face(47, 36, 4, 12),
                   Face(44, 32, 3, 4), Face(47, 32, 3, 4))
        Else
            AddBox(R_ArmGroup, Brush, TexW, TexH, 4, 12, 4, ArmCX, 12, 0,
                   Face(44, 20, 4, 12), Face(52, 20, 4, 12), Face(40, 20, 4, 12), Face(48, 20, 4, 12),
                   Face(44, 16, 4, 4), Face(48, 16, 4, 4))
            AddBox(R_ArmGroup, Brush, TexW, TexH, 4 + Bulge, 12 + Bulge, 4 + Bulge, ArmCX, 12 - Bulge / 2, 0,
                   Face(44, 36, 4, 12), Face(52, 36, 4, 12), Face(40, 36, 4, 12), Face(48, 36, 4, 12),
                   Face(44, 32, 4, 4), Face(48, 32, 4, 4))
        End If

        '左臂
        If IsSlim Then
            AddBox(L_ArmGroup, Brush, TexW, TexH, 3, 12, 4, 4 + 1.5, 12, 0,
                   Face(36, 52, 3, 12), Face(43, 52, 3, 12), Face(32, 52, 4, 12), Face(39, 52, 4, 12),
                   Face(36, 48, 3, 4), Face(39, 48, 3, 4))
            AddBox(L_ArmGroup, Brush, TexW, TexH, 3 + Bulge, 12 + Bulge, 4 + Bulge, 4 + 1.5, 12 - Bulge / 2, 0,
                   Face(52, 52, 3, 12), Face(59, 52, 3, 12), Face(48, 52, 4, 12), Face(55, 52, 4, 12),
                   Face(52, 48, 3, 4), Face(55, 48, 3, 4))
        Else
            AddBox(L_ArmGroup, Brush, TexW, TexH, 4, 12, 4, 6, 12, 0,
                   Face(36, 52, 4, 12), Face(44, 52, 4, 12), Face(32, 52, 4, 12), Face(40, 52, 4, 12),
                   Face(36, 48, 4, 4), Face(40, 48, 4, 4))
            AddBox(L_ArmGroup, Brush, TexW, TexH, 4 + Bulge, 12 + Bulge, 4 + Bulge, 6, 12 - Bulge / 2, 0,
                   Face(52, 52, 4, 12), Face(60, 52, 4, 12), Face(48, 52, 4, 12), Face(56, 52, 4, 12),
                   Face(52, 48, 4, 4), Face(56, 48, 4, 4))
        End If

        '右腿（含裤子层）
        AddBox(R_LegGroup, Brush, TexW, TexH, 4, 12, 4, -2, 0, 0,
               Face(4, 20, 4, 12), Face(12, 20, 4, 12), Face(0, 20, 4, 12), Face(8, 20, 4, 12),
               Face(4, 16, 4, 4), Face(8, 16, 4, 4))
        AddBox(R_LegGroup, Brush, TexW, TexH, 4 + Bulge, 12 + Bulge, 4 + Bulge, -2, -Bulge / 2, 0,
               Face(4, 36, 4, 12), Face(12, 36, 4, 12), Face(0, 36, 4, 12), Face(8, 36, 4, 12),
               Face(4, 32, 4, 4), Face(8, 32, 4, 4))

        '左腿
        AddBox(L_LegGroup, Brush, TexW, TexH, 4, 12, 4, 2, 0, 0,
               Face(20, 52, 4, 12), Face(28, 52, 4, 12), Face(16, 52, 4, 12), Face(24, 52, 4, 12),
               Face(20, 48, 4, 4), Face(24, 48, 4, 4))
        AddBox(L_LegGroup, Brush, TexW, TexH, 4 + Bulge, 12 + Bulge, 4 + Bulge, 2, -Bulge / 2, 0,
               Face(4, 52, 4, 12), Face(12, 52, 4, 12), Face(0, 52, 4, 12), Face(8, 52, 4, 12),
               Face(4, 48, 4, 4), Face(8, 48, 4, 4))

        IsWalking = True
    End Sub

    ''' <summary>
    ''' 判断是否为 3 像素细臂皮肤：细臂在 (47,20) 处是透明的。
    ''' </summary>
    Private Function IsSlimSkin() As Boolean
        Try
            If SkinBitmap.Pic.Height < 64 Then Return False
            Return SkinBitmap.Pic.GetPixel(47, 20).A = 0
        Catch
            Return False
        End Try
    End Function

    Private Function Face(X As Integer, Y As Integer, W As Integer, H As Integer) As Rect
        Return New Rect(X, Y, W, H)
    End Function

    ''' <summary>
    ''' 添加一个长方体。CX 为水平中心，BottomY 为底部高度，Z 固定以 0 为中心。
    ''' Rects 顺序：前、后、左、右、顶、底。
    ''' </summary>
    Private Sub AddBox(Parent As Model3DGroup, Brush As Brush, TexW As Double, TexH As Double,
                       W As Double, H As Double, D As Double, CX As Double, BottomY As Double, CZ As Double,
                       Front As Rect, Back As Rect, LeftFace As Rect, RightFace As Rect, Top As Rect, Bottom As Rect)
        Dim X0 As Double = CX - W / 2, X1 As Double = CX + W / 2
        Dim Y0 As Double = BottomY, Y1 As Double = BottomY + H
        Dim Z0 As Double = CZ - D / 2, Z1 As Double = CZ + D / 2

        '前
        AddQuad(Parent, Brush, TexW, TexH, Front,
                New Point3D(X0, Y0, Z1), New Point3D(X1, Y0, Z1), New Point3D(X1, Y1, Z1), New Point3D(X0, Y1, Z1))
        '后
        AddQuad(Parent, Brush, TexW, TexH, Back,
                New Point3D(X1, Y0, Z0), New Point3D(X0, Y0, Z0), New Point3D(X0, Y1, Z0), New Point3D(X1, Y1, Z0))
        '右（朝 +X）
        AddQuad(Parent, Brush, TexW, TexH, RightFace,
                New Point3D(X1, Y0, Z1), New Point3D(X1, Y0, Z0), New Point3D(X1, Y1, Z0), New Point3D(X1, Y1, Z1))
        '左（朝 -X）
        AddQuad(Parent, Brush, TexW, TexH, LeftFace,
                New Point3D(X0, Y0, Z0), New Point3D(X0, Y0, Z1), New Point3D(X0, Y1, Z1), New Point3D(X0, Y1, Z0))
        '顶
        AddQuad(Parent, Brush, TexW, TexH, Top,
                New Point3D(X0, Y1, Z1), New Point3D(X1, Y1, Z1), New Point3D(X1, Y1, Z0), New Point3D(X0, Y1, Z0))
        '底
        AddQuad(Parent, Brush, TexW, TexH, Bottom,
                New Point3D(X0, Y0, Z0), New Point3D(X1, Y0, Z0), New Point3D(X1, Y0, Z1), New Point3D(X0, Y0, Z1))
    End Sub

    Private Sub AddQuad(Parent As Model3DGroup, Brush As Brush, TexW As Double, TexH As Double, Rect As Rect,
                        P0 As Point3D, P1 As Point3D, P2 As Point3D, P3 As Point3D)
        Dim U0 As Double = Rect.X / TexW
        Dim U1 As Double = (Rect.X + Rect.Width) / TexW
        Dim V0 As Double = Rect.Y / TexH
        Dim V1 As Double = (Rect.Y + Rect.Height) / TexH
        Dim Mesh As New MeshGeometry3D
        Mesh.Positions = New Point3DCollection From {P0, P1, P2, P3}
        Mesh.TextureCoordinates = New PointCollection From {
            New Point(U0, V1), New Point(U1, V1), New Point(U1, V0), New Point(U0, V0)}
        Mesh.TriangleIndices = New Int32Collection From {0, 1, 2, 0, 2, 3}
        Dim Material As New DiffuseMaterial(Brush)
        Parent.Children.Add(New GeometryModel3D(Mesh, Material) With {.BackMaterial = Material})
    End Sub

#End Region

#Region "动画"

    Private Sub OnRendering(sender As Object, e As EventArgs)
        If Not IsWalking OrElse Not IsVisible Then
            LastTick = 0
            Return
        End If
        Dim Tick As Integer = Environment.TickCount
        If LastTick = 0 Then
            LastTick = Tick
            Return
        End If
        Dim Delta As Double = (Tick - LastTick) / 1000.0
        LastTick = Tick
        If Delta <= 0 OrElse Delta > 0.5 Then Return
        '一个完整步幅约 0.8 秒
        Phase += Delta * Math.PI * 2 / 0.8
        If Phase > Math.PI * 2 Then Phase -= Math.PI * 2
        Dim Angle As Double = Math.Sin(Phase) * 30
        R_ArmRotation.Angle = -Angle
        L_ArmRotation.Angle = Angle
        R_LegRotation.Angle = Angle
        L_LegRotation.Angle = -Angle
    End Sub

#End Region

End Class
