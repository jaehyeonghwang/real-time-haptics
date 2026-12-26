using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HapticLens
{
    /// <summary>
    /// GPU pipeline for one analysis stream: luma capture -> FFT -> complex steerable pyramid ->
    /// temporal phase filter -> 2D motion field -> region statistics.
    /// All work is recorded into a CommandBuffer so that it runs right after the lens camera render.
    /// </summary>
    public sealed class HapticLensMotionGPU : IDisposable
    {
        public int Size { get; }
        public int PixelCount { get; }
        public SteerablePyramidFilters Pyramid { get; }
        public MotionAlgorithm Algorithm { get; }
        public float AnalysisRate { get; }
        /// <summary>Length of the DoG kernel in frames (acceleration mode), 0 otherwise.</summary>
        public int KernelLength { get; }
        /// <summary>Delay introduced by the temporal filter (seconds).</summary>
        public double FilterDelaySeconds { get; }
        public ComputeBuffer StatsBuffer => _stats;
        public ComputeBuffer FieldBuffer => _field;
        /// <summary>Rigid fit of the last frame: 0..5 affine parameters, 6 explained share, 7 rigid rms, 8 residual rms.</summary>
        public ComputeBuffer RigidBuffer => _rigid;
        public RenderTexture VisualizationTexture { get; private set; }
        /// <summary>Approximate GPU memory held by this pipeline in bytes.</summary>
        public long GpuBytes { get; }

        readonly ComputeShader _fftCS;
        readonly ComputeShader _motionCS;
        readonly ComputeBuffer _frame, _filters, _bands, _conv, _amp, _dirs, _field, _stats, _weight, _rigid;
        readonly ComputeBuffer _hist, _kernel, _lin;
        readonly float _alphaHi, _alphaLo;
        readonly int _kRows, _kCols, _kCapture, _kApply, _kAccel, _kLinear, _kCombine, _kReduce, _kVis, _kFit, _kSubtract, _kLever, _kMask;
        int _head;
        bool _reset = true;

        static readonly int ID_N = Shader.PropertyToID("_N");
        static readonly int ID_NN = Shader.PropertyToID("_NN");
        static readonly int ID_BatchStride = Shader.PropertyToID("_BatchStride");
        static readonly int ID_Direction = Shader.PropertyToID("_Direction");
        static readonly int ID_Scale = Shader.PropertyToID("_Scale");
        static readonly int ID_Data = Shader.PropertyToID("_Data");
        static readonly int ID_NumBands = Shader.PropertyToID("_NumBands");
        static readonly int ID_NumLevels = Shader.PropertyToID("_NumLevels");
        static readonly int ID_Orientations = Shader.PropertyToID("_Orientations");
        static readonly int ID_Source = Shader.PropertyToID("_Source");
        static readonly int ID_GammaEncode = Shader.PropertyToID("_GammaEncode");
        static readonly int ID_Frame = Shader.PropertyToID("_Frame");
        static readonly int ID_Filters = Shader.PropertyToID("_Filters");
        static readonly int ID_Bands = Shader.PropertyToID("_Bands");
        static readonly int ID_PhaseHist = Shader.PropertyToID("_PhaseHist");
        static readonly int ID_Kernel = Shader.PropertyToID("_Kernel");
        static readonly int ID_K = Shader.PropertyToID("_K");
        static readonly int ID_Head = Shader.PropertyToID("_Head");
        static readonly int ID_Reset = Shader.PropertyToID("_Reset");
        static readonly int ID_RefUnwrap = Shader.PropertyToID("_RefUnwrap");
        static readonly int ID_LinState = Shader.PropertyToID("_LinState");
        static readonly int ID_AlphaHi = Shader.PropertyToID("_AlphaHi");
        static readonly int ID_AlphaLo = Shader.PropertyToID("_AlphaLo");
        static readonly int ID_Conv = Shader.PropertyToID("_Conv");
        static readonly int ID_Amp = Shader.PropertyToID("_Amp");
        static readonly int ID_AmpThreshold = Shader.PropertyToID("_AmpThreshold");
        static readonly int ID_MotionDirs = Shader.PropertyToID("_MotionDirs");
        static readonly int ID_Lambda = Shader.PropertyToID("_Lambda");
        static readonly int ID_MaskDisc = Shader.PropertyToID("_MaskDisc");
        static readonly int ID_MaskRot = Shader.PropertyToID("_MaskRot");
        static readonly int ID_MaskRot2 = Shader.PropertyToID("_MaskRot2");
        static readonly int ID_PhaseBoundPerc = Shader.PropertyToID("_PhaseBoundPerc");
        static readonly int ID_UseShiftCorrection = Shader.PropertyToID("_UseShiftCorrection");
        static readonly int ID_IncludeFinestQuirk = Shader.PropertyToID("_IncludeFinestQuirk");
        static readonly int ID_Field = Shader.PropertyToID("_Field");
        static readonly int ID_Stats = Shader.PropertyToID("_Stats");
        static readonly int ID_Roi = Shader.PropertyToID("_Roi");
        static readonly int ID_NormMin = Shader.PropertyToID("_NormMin");
        static readonly int ID_VisTex = Shader.PropertyToID("_VisTex");
        static readonly int ID_VisScale = Shader.PropertyToID("_VisScale");
        static readonly int ID_Weight = Shader.PropertyToID("_Weight");
        static readonly int ID_Rigid = Shader.PropertyToID("_Rigid");
        static readonly int ID_FitPass = Shader.PropertyToID("_FitPass");
        static readonly int ID_RobustScale = Shader.PropertyToID("_RobustScale");
        static readonly int ID_RigidStrength = Shader.PropertyToID("_RigidStrength");
        static readonly int ID_Grip = Shader.PropertyToID("_Grip");
        static readonly int ID_LeverMax = Shader.PropertyToID("_LeverMax");

        readonly float _phaseBoundPerc;
        readonly bool _finestQuirk;
        readonly bool _refUnwrap;
        readonly float _ampThreshold;

        public HapticLensMotionGPU(ComputeShader fftShader, ComputeShader motionShader, AnalysisSettings settings)
        {
            if (fftShader == null || motionShader == null) throw new ArgumentNullException("Compute shaders missing");
            if (!SystemInfo.supportsComputeShaders) throw new NotSupportedException("Compute shaders are not supported on this device");

            _fftCS = fftShader;
            _motionCS = motionShader;
            Size = settings.Size;
            PixelCount = Size * Size;
            Algorithm = settings.algorithm;
            AnalysisRate = settings.analysisRateHz;
            _phaseBoundPerc = settings.phaseBoundPerc;
            _finestQuirk = settings.includeFinestLevelQuirk;
            _refUnwrap = settings.referencePhaseUnwrap;
            _ampThreshold = settings.amplitudeMask;
            Pyramid = new SteerablePyramidFilters(Size, settings.pyramid);

            _kRows = _fftCS.FindKernel("FFTRows");
            _kCols = _fftCS.FindKernel("FFTCols");
            _kCapture = _motionCS.FindKernel("CaptureLuma");
            _kApply = _motionCS.FindKernel("ApplyFilters");
            _kAccel = _motionCS.FindKernel("TemporalAccel");
            _kLinear = _motionCS.FindKernel("TemporalLinear");
            _kCombine = _motionCS.FindKernel("CombineMotion");
            _kReduce = _motionCS.FindKernel("ReduceStats");
            _kVis = _motionCS.FindKernel("Visualize");
            _kFit = _motionCS.FindKernel("FitRigid");
            _kSubtract = _motionCS.FindKernel("SubtractRigid");
            _kLever = _motionCS.FindKernel("LeverRatio");
            _kMask = _motionCS.FindKernel("MaskField");

            int nn = PixelCount;
            int bands = Pyramid.NumBands;
            long bytes = 0;

            _frame = new ComputeBuffer(nn, 8); bytes += nn * 8L;
            _filters = new ComputeBuffer(bands * nn, 4); bytes += bands * nn * 4L;
            _filters.SetData(Pyramid.Filters);
            _bands = new ComputeBuffer(bands * nn, 8); bytes += bands * nn * 8L;
            _conv = new ComputeBuffer(bands * nn, 4); bytes += bands * nn * 4L;
            _amp = new ComputeBuffer(bands * nn, 4); bytes += bands * nn * 4L;
            _dirs = new ComputeBuffer(Pyramid.Orientations, 8);
            _dirs.SetData(Pyramid.MotionDirs);
            _field = new ComputeBuffer(nn, 8); bytes += nn * 8L;
            _stats = new ComputeBuffer(32, 4);
            _weight = new ComputeBuffer(nn, 4); bytes += nn * 4L;
            _rigid = new ComputeBuffer(16, 4);
            _rigid.SetData(new float[16]);

            if (Algorithm == MotionAlgorithm.AccelerationPhase)
            {
                float[] kernel = settings.accelKernel == AccelKernel.SecondDifference
                    ? TemporalKernels.SecondDifference()
                    : TemporalKernels.DifferenceOfGaussians(AnalysisRate, settings.motionFreqHz);
                KernelLength = kernel.Length;
                FilterDelaySeconds = TemporalKernels.DoGDelaySeconds(KernelLength, AnalysisRate);
                _kernel = new ComputeBuffer(KernelLength, 4);
                _kernel.SetData(kernel);
                _hist = new ComputeBuffer(bands * KernelLength * nn, 4); bytes += (long)bands * KernelLength * nn * 4L;
                _lin = new ComputeBuffer(1, 16); // dummy binding
            }
            else
            {
                KernelLength = 0;
                float lo = Mathf.Max(0.01f, settings.linearLowHz);
                float hi = Mathf.Clamp(settings.linearHighHz, lo + 0.01f, AnalysisRate * 0.5f - 0.01f);
                _alphaHi = TemporalKernels.OnePoleAlpha(hi, AnalysisRate);
                _alphaLo = TemporalKernels.OnePoleAlpha(lo, AnalysisRate);
                FilterDelaySeconds = 1.0 / (2.0 * Math.PI * hi);
                _lin = new ComputeBuffer(bands * nn, 16); bytes += bands * nn * 16L;
                _kernel = new ComputeBuffer(1, 4);
                _hist = new ComputeBuffer(1, 4);
            }

            VisualizationTexture = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                enableRandomWrite = true,
                filterMode = FilterMode.Point,
                name = "HapticLens Motion Field",
            };
            VisualizationTexture.Create();
            GpuBytes = bytes;
        }

        /// <summary>Forget the temporal history (the next frame becomes the reference frame).</summary>
        public void ResetHistory() => _reset = true;

        /// <summary>Upload a luma frame (row-major, y up, values 0..1) instead of capturing a texture.</summary>
        public void UploadLuma(float[] luma)
        {
            if (luma.Length != PixelCount) throw new ArgumentException("Luma frame has the wrong size");
            var complex = new Vector2[PixelCount];
            for (int i = 0; i < PixelCount; i++) complex[i] = new Vector2(luma[i], 0f);
            _frame.SetData(complex);
        }

        public void EnqueueCapture(CommandBuffer cmd, Texture source, bool sourceIsLinear)
        {
            SetCommon(cmd);
            cmd.SetComputeFloatParam(_motionCS, ID_GammaEncode, sourceIsLinear ? 1f : 0f);
            cmd.SetComputeTextureParam(_motionCS, _kCapture, ID_Source, source);
            cmd.SetComputeBufferParam(_motionCS, _kCapture, ID_Frame, _frame);
            int g = (Size + 7) / 8;
            cmd.DispatchCompute(_motionCS, _kCapture, g, g, 1);
        }

        /// <summary>Records the full analysis of the frame currently held in the frame buffer.</summary>
        /// <param name="roi">Region of interest in analysis pixels (x, y from the bottom-left).</param>
        /// <param name="normMin">Running minimum of the motion magnitude (for angle-based extraction).</param>
        /// <param name="rigid">Rigid motion removal; null = none (reference HapticLens behaviour, no fit either).</param>
        /// <param name="lever">Lever ratio about <paramref name="grip"/> (measured whenever given, enabled or not); null = none.</param>
        /// <param name="grip">Grip point in normalised image coordinates [-1, 1].</param>
        public void EnqueueAnalysis(CommandBuffer cmd, RectInt roi, float normMin, bool visualize, float visScale,
            RigidMotionSettings rigid = null, LeverSettings lever = null, Vector2 grip = default, Vector4 mask = default,
            Matrix4x4 maskRot = default, Matrix4x4 maskRot2 = default)
        {
            int n = Size;
            int nn = PixelCount;
            int bands = Pyramid.NumBands;
            int groups = (nn + 63) / 64;
            SetCommon(cmd);

            // 1. Forward FFT of the frame (in place).
            FFT(cmd, _frame, 1, -1f, 1f);

            // 2. Sub-band spectra.
            cmd.SetComputeBufferParam(_motionCS, _kApply, ID_Frame, _frame);
            cmd.SetComputeBufferParam(_motionCS, _kApply, ID_Filters, _filters);
            cmd.SetComputeBufferParam(_motionCS, _kApply, ID_Bands, _bands);
            cmd.DispatchCompute(_motionCS, _kApply, groups, bands, 1);

            // 3. Inverse FFT of every band (numpy ifft2 normalisation: 1/N per axis).
            FFT(cmd, _bands, bands, +1f, 1f / n);

            // 4. Temporal filtering of the local phase.
            bool reset = _reset;
            _reset = false;
            cmd.SetComputeIntParam(_motionCS, ID_Reset, reset ? 1 : 0);
            if (Algorithm == MotionAlgorithm.AccelerationPhase)
            {
                _head = reset ? 0 : (_head + 1) % KernelLength;
                cmd.SetComputeIntParam(_motionCS, ID_K, KernelLength);
                cmd.SetComputeIntParam(_motionCS, ID_Head, _head);
                cmd.SetComputeIntParam(_motionCS, ID_RefUnwrap, _refUnwrap ? 1 : 0);
                cmd.SetComputeBufferParam(_motionCS, _kAccel, ID_Bands, _bands);
                cmd.SetComputeBufferParam(_motionCS, _kAccel, ID_PhaseHist, _hist);
                cmd.SetComputeBufferParam(_motionCS, _kAccel, ID_Kernel, _kernel);
                cmd.SetComputeBufferParam(_motionCS, _kAccel, ID_Conv, _conv);
                cmd.SetComputeBufferParam(_motionCS, _kAccel, ID_Amp, _amp);
                cmd.DispatchCompute(_motionCS, _kAccel, groups, bands, 1);
            }
            else
            {
                cmd.SetComputeFloatParam(_motionCS, ID_AlphaHi, _alphaHi);
                cmd.SetComputeFloatParam(_motionCS, ID_AlphaLo, _alphaLo);
                cmd.SetComputeBufferParam(_motionCS, _kLinear, ID_Bands, _bands);
                cmd.SetComputeBufferParam(_motionCS, _kLinear, ID_LinState, _lin);
                cmd.SetComputeBufferParam(_motionCS, _kLinear, ID_Conv, _conv);
                cmd.SetComputeBufferParam(_motionCS, _kLinear, ID_Amp, _amp);
                cmd.DispatchCompute(_motionCS, _kLinear, groups, bands, 1);
            }

            // 5. Combine bands into a 2D motion field.
            cmd.SetComputeFloatParam(_motionCS, ID_Lambda, Pyramid.Lambda);
            cmd.SetComputeFloatParam(_motionCS, ID_PhaseBoundPerc, _phaseBoundPerc);
            cmd.SetComputeIntParam(_motionCS, ID_UseShiftCorrection, Algorithm == MotionAlgorithm.AccelerationPhase ? 1 : 0);
            cmd.SetComputeIntParam(_motionCS, ID_IncludeFinestQuirk, _finestQuirk ? 1 : 0);
            cmd.SetComputeFloatParam(_motionCS, ID_AmpThreshold, _ampThreshold);
            cmd.SetComputeBufferParam(_motionCS, _kCombine, ID_Conv, _conv);
            cmd.SetComputeBufferParam(_motionCS, _kCombine, ID_Amp, _amp);
            cmd.SetComputeBufferParam(_motionCS, _kCombine, ID_MotionDirs, _dirs);
            cmd.SetComputeBufferParam(_motionCS, _kCombine, ID_Field, _field);
            cmd.SetComputeBufferParam(_motionCS, _kCombine, ID_Weight, _weight);
            cmd.DispatchCompute(_motionCS, _kCombine, groups, 1, 1);

            // 5a. Region mask (scene region conditions): drop the field outside / inside a disc.
            if (mask.w != 0f)
            {
                cmd.SetComputeVectorParam(_motionCS, ID_MaskDisc, mask);
                cmd.SetComputeMatrixParam(_motionCS, ID_MaskRot, maskRot);
                cmd.SetComputeMatrixParam(_motionCS, ID_MaskRot2, maskRot2);
                cmd.SetComputeBufferParam(_motionCS, _kMask, ID_Field, _field);
                cmd.SetComputeBufferParam(_motionCS, _kMask, ID_Weight, _weight);
                cmd.DispatchCompute(_motionCS, _kMask, groups, 1, 1);
            }

            // 5b. Rigid (hand-made) motion: fit an affine field over the whole image, optionally subtract it.
            //     The fit always runs when settings are given, so the explained share is measured in both conditions.
            if (rigid != null)
            {
                cmd.SetComputeFloatParam(_motionCS, ID_RobustScale, Mathf.Max(0.1f, rigid.robustScale));
                cmd.SetComputeBufferParam(_motionCS, _kFit, ID_Field, _field);
                cmd.SetComputeBufferParam(_motionCS, _kFit, ID_Weight, _weight);
                cmd.SetComputeBufferParam(_motionCS, _kFit, ID_Rigid, _rigid);
                int passes = Mathf.Clamp(rigid.passes, 1, 6);
                for (int pass = 0; pass < passes; pass++)
                {
                    cmd.SetComputeIntParam(_motionCS, ID_FitPass, pass);
                    cmd.DispatchCompute(_motionCS, _kFit, 1, 1, 1);
                }
                float strength = rigid.enabled ? Mathf.Clamp01(rigid.strength) : 0f;
                if (strength > 0f)
                {
                    cmd.SetComputeFloatParam(_motionCS, ID_RigidStrength, strength);
                    cmd.SetComputeBufferParam(_motionCS, _kSubtract, ID_Field, _field);
                    cmd.SetComputeBufferParam(_motionCS, _kSubtract, ID_Weight, _weight);
                    cmd.SetComputeBufferParam(_motionCS, _kSubtract, ID_Rigid, _rigid);
                    cmd.DispatchCompute(_motionCS, _kSubtract, groups, 1, 1);
                }
            }

            // 5c. Lever ratio: how far from the hand the motion happens (the field is not changed; the controller
            //     turns the ratio into a gain after the normalisation).
            if (lever != null)
            {
                cmd.SetComputeVectorParam(_motionCS, ID_Grip, new Vector4(grip.x, grip.y, 0f, 0f));
                cmd.SetComputeFloatParam(_motionCS, ID_LeverMax, Mathf.Max(1f, lever.pixelCap));
                cmd.SetComputeBufferParam(_motionCS, _kLever, ID_Field, _field);
                cmd.SetComputeBufferParam(_motionCS, _kLever, ID_Weight, _weight);
                cmd.SetComputeBufferParam(_motionCS, _kLever, ID_Rigid, _rigid);
                cmd.DispatchCompute(_motionCS, _kLever, 1, 1, 1);
            }

            // 6. Region statistics.
            cmd.SetComputeVectorParam(_motionCS, ID_Roi, new Vector4(roi.xMin, roi.yMin, roi.xMax, roi.yMax));
            cmd.SetComputeFloatParam(_motionCS, ID_NormMin, normMin);
            cmd.SetComputeBufferParam(_motionCS, _kReduce, ID_Field, _field);
            cmd.SetComputeBufferParam(_motionCS, _kReduce, ID_Weight, _weight); // pixels a region mask dropped (weight < 0) are skipped
            cmd.SetComputeBufferParam(_motionCS, _kReduce, ID_Stats, _stats);
            cmd.SetComputeBufferParam(_motionCS, _kReduce, ID_Rigid, _rigid);
            cmd.DispatchCompute(_motionCS, _kReduce, 1, 1, 1);

            if (visualize)
            {
                cmd.SetComputeFloatParam(_motionCS, ID_VisScale, visScale);
                cmd.SetComputeBufferParam(_motionCS, _kVis, ID_Field, _field);
                cmd.SetComputeTextureParam(_motionCS, _kVis, ID_VisTex, VisualizationTexture);
                int g = (n + 7) / 8;
                cmd.DispatchCompute(_motionCS, _kVis, g, g, 1);
            }
        }

        void SetCommon(CommandBuffer cmd)
        {
            cmd.SetComputeIntParam(_motionCS, ID_N, Size);
            cmd.SetComputeIntParam(_motionCS, ID_NN, PixelCount);
            cmd.SetComputeIntParam(_motionCS, ID_NumBands, Pyramid.NumBands);
            cmd.SetComputeIntParam(_motionCS, ID_NumLevels, Pyramid.NumLevels);
            cmd.SetComputeIntParam(_motionCS, ID_Orientations, Pyramid.Orientations);
        }

        void FFT(CommandBuffer cmd, ComputeBuffer data, int batch, float direction, float scalePerAxis)
        {
            cmd.SetComputeIntParam(_fftCS, ID_N, Size);
            cmd.SetComputeIntParam(_fftCS, ID_BatchStride, PixelCount);
            cmd.SetComputeFloatParam(_fftCS, ID_Direction, direction);
            cmd.SetComputeFloatParam(_fftCS, ID_Scale, scalePerAxis);
            cmd.SetComputeBufferParam(_fftCS, _kRows, ID_Data, data);
            cmd.DispatchCompute(_fftCS, _kRows, Size, batch, 1);
            cmd.SetComputeBufferParam(_fftCS, _kCols, ID_Data, data);
            cmd.DispatchCompute(_fftCS, _kCols, Size, batch, 1);
        }

        public void Dispose()
        {
            _frame?.Release();
            _filters?.Release();
            _bands?.Release();
            _conv?.Release();
            _amp?.Release();
            _dirs?.Release();
            _field?.Release();
            _stats?.Release();
            _weight?.Release();
            _rigid?.Release();
            _hist?.Release();
            _kernel?.Release();
            _lin?.Release();
            if (VisualizationTexture != null)
            {
                VisualizationTexture.Release();
                if (Application.isPlaying) UnityEngine.Object.Destroy(VisualizationTexture);
                else UnityEngine.Object.DestroyImmediate(VisualizationTexture);
                VisualizationTexture = null;
            }
        }
    }
}
