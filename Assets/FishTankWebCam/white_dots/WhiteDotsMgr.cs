using UnityEngine;
using Unity.InferenceEngine;

public class DotCounterInference : MonoBehaviour
{
    [Header("Model & Input")]
    [Tooltip("Drag your dot_counter.onnx asset here")]
    public ModelAsset onnxModelAsset;

    [Tooltip("512x512 RGB Texture2D (Ensure Read/Write is enabled in Texture Import Settings)")]
    public Texture2D inputTexture;

    private Model runtimeModel;
    private Worker worker;

    void Start()
    {
        if (onnxModelAsset == null || inputTexture == null)
        {
            Debug.LogError("Please assign both the ONNX ModelAsset and the Input Texture2D.");
            return;
        }

        // 1. Load the ONNX model and create a GPU/CPU execution worker
        runtimeModel = ModelLoader.Load(onnxModelAsset);
        worker = new Worker(runtimeModel, BackendType.GPUCompute);

        // 2. Run inference
        int predictedDots = CountDots(inputTexture);
        Debug.Log($"Predicted Dot Count: {predictedDots}");
    }

    public int CountDots(Texture2D tex)
    {
        float t = Time.realtimeSinceStartup;
        // Configure texture conversion to match PyTorch's ToTensor() format:
        // Shape: [1, 3, 512, 512], RGB channels, normalized to [0.0, 1.0]
        var transform = new TextureTransform()
            .SetDimensions(width: 512, height: 512, channels: 3)
            .SetTensorLayout(TensorLayout.NCHW);

        // Convert Texture2D directly into an input Tensor
        using Tensor<float> inputTensor = TextureConverter.ToTensor(tex, transform);

        // Execute the neural network
        worker.Schedule(inputTensor);

        // Retrieve the output tensor ("dot_count")
        Tensor<float> outputTensor = worker.PeekOutput("dot_count") as Tensor<float>;

        // Read back the result from GPU to CPU
        using var cpuCopy = outputTensor.ReadbackAndClone();
        float rawCount = cpuCopy[0];

        // Round to nearest integer and clamp at 0
        t = Time.realtimeSinceStartup - t;
        Debug.Log("infer: " + t.ToString("F2") + "\n");
        return Mathf.Max(0, Mathf.RoundToInt(rawCount));
    }

    void OnDestroy()
    {
        // Always dispose the worker to prevent native memory leaks
        worker?.Dispose();
    }
}
