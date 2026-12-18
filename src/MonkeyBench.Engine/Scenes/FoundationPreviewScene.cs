using System.Numerics;
using System.Runtime.InteropServices;
using MonkeyBench.Core.Models;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace MonkeyBench.Engine.Scenes;

/// <summary>
/// Phase 1 WinPE-safe procedural DirectX 11 foundation scene.
/// Proves precompiled .cso shaders, procedural mesh generation, per-mode switching,
/// and clean COM resource disposal without external assets or d3dcompiler_47.dll.
/// </summary>
public sealed class FoundationPreviewScene : ISceneMode
{
    [StructLayout(LayoutKind.Sequential)]
    private struct VertexPosNormColor
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector4 Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SceneConstants
    {
        public Matrix4x4 WorldViewProj;
        public Matrix4x4 World;
        public Vector4 LightDirAndTime;
    }

    private ID3D11VertexShader? _vertexShader;
    private ID3D11PixelShader? _pixelShader;
    private ID3D11InputLayout? _inputLayout;
    private ID3D11Buffer? _constantBuffer;
    private ID3D11Buffer? _solidVertexBuffer;
    private ID3D11Buffer? _solidIndexBuffer;
    private int _solidIndexCount;
    private ID3D11Buffer? _gridVertexBuffer;
    private int _gridVertexCount;
    private ID3D11RasterizerState? _rasterizerState;
    private ID3D11DepthStencilState? _depthState;

    private double _elapsed;
    private bool _disposed;

    public FoundationPreviewScene(TestMode mode)
    {
        Mode = mode;
    }

    public TestMode Mode { get; }

    public string? SubtleCornerTag => Mode switch
    {
        TestMode.Stability => "Fase 1 • Preview Estabilidade",
        TestMode.Performance => "Fase 1 • Preview Desempenho",
        TestMode.Gaming => "Fase 1 • Preview Gaming",
        _ => null
    };

    public void Initialize(ID3D11Device device)
    {
        byte[] vsBytes = EmbeddedShaderLoader.LoadRequired(
            typeof(FoundationPreviewScene).Assembly,
            "MonkeyBench.Engine.Shaders.SceneBasicVS.cso");
        byte[] psBytes = EmbeddedShaderLoader.LoadRequired(
            typeof(FoundationPreviewScene).Assembly,
            "MonkeyBench.Engine.Shaders.SceneBasicPS.cso");

        _vertexShader = device.CreateVertexShader(vsBytes);
        _pixelShader = device.CreatePixelShader(psBytes);

        var inputElements = new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 24, 0)
        };
        _inputLayout = device.CreateInputLayout(inputElements, vsBytes);

        _constantBuffer = device.CreateBuffer(
            (uint)Marshal.SizeOf<SceneConstants>(),
            BindFlags.ConstantBuffer,
            ResourceUsage.Dynamic,
            CpuAccessFlags.Write);

        BuildOctahedronMesh(device);
        BuildPerspectiveGrid(device);

        _rasterizerState = device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            FrontCounterClockwise = false,
            DepthClipEnable = true
        });

        _depthState = device.CreateDepthStencilState(new DepthStencilDescription
        {
            DepthEnable = true,
            DepthWriteMask = DepthWriteMask.All,
            DepthFunc = ComparisonFunction.LessEqual
        });
    }

    public void Update(double deltaSeconds, AppSettings settings, bool isRunning)
    {
        if (!isRunning)
        {
            return;
        }

        double speed = Mode switch
        {
            TestMode.Stability => 0.55,
            TestMode.Performance => 0.85,
            TestMode.Gaming => 1.45,
            _ => 0.6
        };

        _elapsed += deltaSeconds * speed;
    }

    public void Render(ID3D11DeviceContext context, int viewportWidth, int viewportHeight)
    {
        if (_vertexShader is null || _pixelShader is null || _inputLayout is null || _constantBuffer is null)
        {
            return;
        }

        float aspect = Math.Max(0.25f, viewportWidth / (float)Math.Max(1, viewportHeight));
        float camAngle = (float)(_elapsed * 0.35);
        Vector3 eye = new(MathF.Sin(camAngle) * 5.2f, 2.35f + MathF.Sin((float)_elapsed * 0.7f) * 0.25f, -MathF.Cos(camAngle) * 5.2f);
        Matrix4x4 view = Matrix4x4.CreateLookAt(eye, new Vector3(0f, 0.35f, 0f), Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.4f, aspect, 0.1f, 100f);
        Matrix4x4 viewProj = view * proj;

        context.IASetInputLayout(_inputLayout);
        context.VSSetShader(_vertexShader);
        context.PSSetShader(_pixelShader);
        context.VSSetConstantBuffer(0, _constantBuffer);
        context.PSSetConstantBuffer(0, _constantBuffer);
        context.RSSetState(_rasterizerState);
        context.OMSetDepthStencilState(_depthState);

        uint stride = (uint)Marshal.SizeOf<VertexPosNormColor>();

        // 1. Render ground grid
        if (_gridVertexBuffer is not null && _gridVertexCount > 0)
        {
            Matrix4x4 gridWorld = Matrix4x4.CreateTranslation(0f, -1.25f, 0f);
            UpdateConstants(context, gridWorld, viewProj);
            context.IASetPrimitiveTopology(PrimitiveTopology.LineList);
            context.IASetVertexBuffer(0, _gridVertexBuffer, stride);
            context.Draw((uint)_gridVertexCount, 0);
        }

        // 2. Render rotating faceted central mesh
        if (_solidVertexBuffer is not null && _solidIndexBuffer is not null && _solidIndexCount > 0)
        {
            float t = (float)_elapsed;
            Matrix4x4 world =
                Matrix4x4.CreateScale(1.15f) *
                Matrix4x4.CreateRotationY(t * 1.1f) *
                Matrix4x4.CreateRotationX(MathF.Sin(t * 0.7f) * 0.35f) *
                Matrix4x4.CreateTranslation(0f, 0.35f + MathF.Sin(t * 1.4f) * 0.18f, 0f);

            UpdateConstants(context, world, viewProj);
            context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            context.IASetVertexBuffer(0, _solidVertexBuffer, stride);
            context.IASetIndexBuffer(_solidIndexBuffer, Format.R16_UInt, 0);
            context.DrawIndexed((uint)_solidIndexCount, 0, 0);
        }
    }

    private void UpdateConstants(ID3D11DeviceContext context, Matrix4x4 world, Matrix4x4 viewProj)
    {
        if (_constantBuffer is null) return;

        var data = new SceneConstants
        {
            WorldViewProj = world * viewProj,
            World = world,
            LightDirAndTime = new Vector4(0.55f, 0.85f, -0.45f, (float)_elapsed)
        };

        MappedSubresource mapped = context.Map(_constantBuffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            Marshal.StructureToPtr(data, mapped.DataPointer, false);
        }
        finally
        {
            context.Unmap(_constantBuffer, 0);
        }
    }

    private void BuildOctahedronMesh(ID3D11Device device)
    {
        Vector4 primaryColor = Mode switch
        {
            TestMode.Stability => new Vector4(0.22f, 0.72f, 0.96f, 1.0f),
            TestMode.Performance => new Vector4(0.20f, 0.80f, 0.56f, 1.0f),
            TestMode.Gaming => new Vector4(0.96f, 0.45f, 0.22f, 1.0f),
            _ => new Vector4(0.30f, 0.70f, 0.95f, 1.0f)
        };

        Vector4 accentColor = Mode switch
        {
            TestMode.Stability => new Vector4(0.14f, 0.44f, 0.78f, 1.0f),
            TestMode.Performance => new Vector4(0.86f, 0.68f, 0.24f, 1.0f),
            TestMode.Gaming => new Vector4(0.65f, 0.30f, 0.96f, 1.0f),
            _ => new Vector4(0.20f, 0.45f, 0.80f, 1.0f)
        };

        Vector3 top = new(0, 1.15f, 0);
        Vector3 bottom = new(0, -1.15f, 0);
        Vector3 front = new(0, 0, -1f);
        Vector3 right = new(1f, 0, 0);
        Vector3 back = new(0, 0, 1f);
        Vector3 left = new(-1f, 0, 0);

        var vertices = new List<VertexPosNormColor>(24);
        var indices = new List<ushort>(24);

        void AddFace(Vector3 a, Vector3 b, Vector3 c, Vector4 color)
        {
            Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            Vector3 centroid = (a + b + c) / 3f;
            if (Vector3.Dot(normal, centroid) < 0f)
            {
                normal = -normal;
            }
            ushort start = (ushort)vertices.Count;
            vertices.Add(new VertexPosNormColor { Position = a, Normal = normal, Color = color });
            vertices.Add(new VertexPosNormColor { Position = b, Normal = normal, Color = color });
            vertices.Add(new VertexPosNormColor { Position = c, Normal = normal, Color = color });
            indices.Add(start);
            indices.Add((ushort)(start + 1));
            indices.Add((ushort)(start + 2));
        }

        AddFace(top, right, front, primaryColor);
        AddFace(top, back, right, accentColor);
        AddFace(top, left, back, primaryColor);
        AddFace(top, front, left, accentColor);

        AddFace(bottom, front, right, accentColor);
        AddFace(bottom, right, back, primaryColor);
        AddFace(bottom, back, left, accentColor);
        AddFace(bottom, left, front, primaryColor);

        _solidVertexBuffer = device.CreateBuffer(vertices.ToArray(), BindFlags.VertexBuffer);
        _solidIndexBuffer = device.CreateBuffer(indices.ToArray(), BindFlags.IndexBuffer);
        _solidIndexCount = indices.Count;
    }

    private void BuildPerspectiveGrid(ID3D11Device device)
    {
        const int halfLines = 10;
        const float spacing = 0.85f;
        float extent = halfLines * spacing;
        Vector4 gridColor = new(0.24f, 0.36f, 0.52f, 1.0f);
        Vector3 up = Vector3.UnitY;

        var lines = new List<VertexPosNormColor>((halfLines * 2 + 1) * 4);
        for (int i = -halfLines; i <= halfLines; i++)
        {
            float p = i * spacing;
            lines.Add(new VertexPosNormColor { Position = new Vector3(-extent, 0, p), Normal = up, Color = gridColor });
            lines.Add(new VertexPosNormColor { Position = new Vector3(extent, 0, p), Normal = up, Color = gridColor });

            lines.Add(new VertexPosNormColor { Position = new Vector3(p, 0, -extent), Normal = up, Color = gridColor });
            lines.Add(new VertexPosNormColor { Position = new Vector3(p, 0, extent), Normal = up, Color = gridColor });
        }

        _gridVertexBuffer = device.CreateBuffer(lines.ToArray(), BindFlags.VertexBuffer);
        _gridVertexCount = lines.Count;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _depthState?.Dispose();
        _rasterizerState?.Dispose();
        _gridVertexBuffer?.Dispose();
        _solidIndexBuffer?.Dispose();
        _solidVertexBuffer?.Dispose();
        _constantBuffer?.Dispose();
        _inputLayout?.Dispose();
        _pixelShader?.Dispose();
        _vertexShader?.Dispose();
    }
}
