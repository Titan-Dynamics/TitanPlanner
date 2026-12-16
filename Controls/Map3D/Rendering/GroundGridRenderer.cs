using System;
using System.Reflection;
using log4net;
using OpenTK;
using OpenTK.Graphics.ES20;

namespace MissionPlanner.Controls.Scene3D
{
    /// <summary>
    /// The floor under the terrain while it loads: a level grid just below the ground, seen where there is no terrain
    /// yet and through what is still too coarse to look at (<see cref="TerrainEngine"/> fades that out). Its lines are
    /// 10, 100 and 1000 m apart and stay where they are on the ground as the view moves.
    /// </summary>
    public sealed class GroundGridRenderer : IDisposable
    {
        /// <summary>Meters below the ground under the view's center.</summary>
        const double Depth = 3;

        /// <summary>Meters between the widest lines, which the others divide: where the pattern repeats.</summary>
        const double WidestLines = 1000;

        // it fades into the horizon well before the terrain does, which by then is fine enough to be drawn itself
        const double FadeStart = 0.08, FadeEnd = 0.5;

        static readonly ILog log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        readonly StreamBuffer _buffer = new StreamBuffer();
        readonly float[] _vertices = new float[4 * 3];
        GLProgram _program;

        // a driver that rejects the shader goes without the grid rather than failing every frame
        bool _failed;

        /// <summary>
        /// Draws it behind everything: after the sky, before the terrain, which covers it whatever its height.
        /// </summary>
        public void Draw(WorldFrame frame, double cameraX, double cameraY, double cameraZ, double groundHeight,
            double viewRadius, float[] horizonColor, ref Matrix4 projection, ref Matrix4 view)
        {
            double height = groundHeight - Depth;
            if (_failed || cameraZ <= height)
                return;

            if (_program == null)
            {
                try
                {
                    _program = GLProgram.Create(Shaders.GroundGridVertex, Shaders.GroundGridFragment);
                }
                catch (Exception ex)
                {
                    _failed = true;
                    log.Error(ex);
                    return;
                }
            }

            double half = viewRadius * FadeEnd;
            for (int corner = 0, o = 0; corner < 4; corner++)
            {
                _vertices[o++] = (float)(cameraX + ((corner & 1) == 0 ? -half : half));
                _vertices[o++] = (float)(cameraY + ((corner & 2) == 0 ? -half : half));
                _vertices[o++] = (float)height;
            }

            GL.Disable(EnableCap.DepthTest);
            GL.DepthMask(false);
            GL.Enable(EnableCap.Blend);
            GL.BlendFunc(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha);

            _program.Use();
            _program.SetMatrix("Projection", ref projection);
            _program.SetMatrix("ModelView", ref view);
            _program.SetVector2("Origin", Within(frame.OriginEasting), Within(frame.OriginNorthing));
            _program.SetVector2("Camera", (float)cameraX, (float)cameraY);
            _program.SetFloat("FadeStart", (float)(viewRadius * FadeStart));
            _program.SetFloat("FadeEnd", (float)(viewRadius * FadeEnd));
            _program.SetColor("HorizonColor", horizonColor[0], horizonColor[1], horizonColor[2], 1);

            _buffer.Upload(_vertices, _vertices.Length);
            _program.Pointer("Position", 3, 3, 0);
            GL.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
            _program.DisablePointer("Position");
            GL.BindBuffer(BufferTarget.ArrayBuffer, 0);

            GL.Disable(EnableCap.Blend);
            GL.DepthMask(true);
        }

        // the scene's origin within the pattern: its easting and northing themselves are too large for the shader
        static float Within(double meters)
        {
            return (float)(meters - Math.Floor(meters / WidestLines) * WidestLines);
        }

        public void Dispose()
        {
            _buffer.Dispose();
            _program?.Dispose();
        }
    }
}
