using System.Collections.Generic;
using Unity.InferenceEngine;
using UnityEngine;

public class DetectMgr : MonoBehaviour
{
    public GlobalsMgr1 g;
    public VideoFrameGrabber videoFrameGrabber;
    public WebcamFrameGrabber webcamFrameGrabber;
    public NmsVisualizer nmsVisualizer;
    float timestamp;

    struct Detection
    {
        public Rect rect; 
        public float score;
    }

    void Start()
    {
       g.runtimeModel = ModelLoader.Load(g.modelAsset);
        g.worker = new Worker(g.runtimeModel, BackendType.GPUCompute);

        g.outputTexture = new Texture2D(g.width, g.height, TextureFormat.RGBA32, false);

        if (g.ynWebcam) {
            webcamFrameGrabber.StartWebcam();
        } else
        {
            videoFrameGrabber.StartVideo();
        }

        InvokeRepeating(nameof(Fps), 1, 1);
    }

    void Update()
    {
        if (g.ynWebcam)
        {
            webcamFrameGrabber.UpdateWebcam();
            InferTexture2D(g.extractedFrameWebcam);  
        } else
        {
            if (g.extractedFrameVideo != null)
            {
                InferTexture2D(g.extractedFrameVideo);  
            }
        }
        g.cntFps++;
    }

    void Fps()
    {
        g.textFps.text = "fps: " + g.cntFps;
        g.cntFps = 0;
    }

    void InferTexture2D(Texture2D tex)
    {
        Texture2D texInference = TextureExtensions.Resized(tex, 640, 640);
        g.material.mainTexture = texInference;
        RunInference(texInference);
    }

    public void RunInference(Texture2D tex)
    {
        float t = Time.realtimeSinceStartup;
        using Tensor<float> inputTensor = TextureConverter.ToTensor(tex, tex.width, tex.height, 3);
        g.worker.Schedule(inputTensor);
        Tensor<float> outputTensor = g.worker.PeekOutput() as Tensor<float>;
        List<Detection> candidates = ParseYOLOv8Output(outputTensor);
        List<Detection> finalDetections = ApplyNMS(candidates, g.iouThreshold);
        RenderDetections(tex, finalDetections);
        if (Time.realtimeSinceStartup - timestamp > 1)
        {
            t = Time.realtimeSinceStartup - t;
            Debug.Log("inference: " + t + "\n");
            timestamp = Time.realtimeSinceStartup;
        }
    }

    private List<Detection> ParseYOLOv8Output(Tensor<float> output)
    {
        List<Detection> list = new List<Detection>();
        int numAttributes = output.shape[1]; // 84
        int numAnchors = output.shape[2];    // 8400
        float[] data = output.DownloadToArray(); //.ToReadOnlyArray();
        for (int anchorIdx = 0; anchorIdx < numAnchors; anchorIdx++)
        {
            // Class index 0 is "person". 
            // In the flat layout array, rows are staggered by anchor layout:
            // Attribute indices: 0=cx, 1=cy, 2=w, 3=h, 4=person_score, 5=bike_score...
            float personScore = data[(4 * numAnchors) + anchorIdx];

            if (personScore >= g.confidenceThreshold)
            {
                // Fetch bounding box centers and dimensions (relative to 640x640 internal size)
                float cx = data[(0 * numAnchors) + anchorIdx] / g.width;
                float cy = data[(1 * numAnchors) + anchorIdx] / g.height;
                float w  = data[(2 * numAnchors) + anchorIdx] / g.width;
                float h  = data[(3 * numAnchors) + anchorIdx] / g.height;

                // Convert center-based box coordinates [cx, cy, w, h] to corner-based [xMin, yMin]
                float xMin = Mathf.Clamp01(cx - (w / 2f));
                float yMin = Mathf.Clamp01(cy - (h / 2f));

                float ccx = xMin + w/2;
                float ccy = yMin + h/2;
                g.g0.coords = new(ccx, ccy);
                if (g.g0.coordsCount == 0 || ccx < g.g0.coordsMin.x) g.g0.coordsMin.x = ccx;
                if (g.g0.coordsCount == 0 || ccy < g.g0.coordsMin.y) g.g0.coordsMin.y = ccy;
                if (g.g0.coordsCount == 0 || ccx > g.g0.coordsMax.x) g.g0.coordsMax.x = ccx;
                if (g.g0.coordsCount == 0 || ccy > g.g0.coordsMax.y) g.g0.coordsMax.y = ccy;
                g.g0.coordsCount++;
                Detection d = new Detection
                {
                    rect = new Rect(xMin, yMin, w, h),
                    score = personScore
                };
                list.Add(d);
            }
        }
        return list;
    }

    private List<Detection> ApplyNMS(List<Detection> boxes, float iouThresh)
    {
        // Sort items highest confidence scores first
        boxes.Sort((a, b) => b.score.CompareTo(a.score));

        List<Detection> isActive = new List<Detection>(boxes);
        List<Detection> result = new List<Detection>();

        while (isActive.Count > 0)
        {
            Detection current = isActive[0];
            result.Add(current);
            isActive.RemoveAt(0);

            for (int i = isActive.Count - 1; i >= 0; i--)
            {
                if (CalculateIoU(current.rect, isActive[i].rect) > iouThresh)
                {
                    isActive.RemoveAt(i);
                }
            }
        }
        return result;
    }

    private float CalculateIoU(Rect boxA, Rect boxB)
    {
        float intersectionArea = Mathf.Max(0, Mathf.Min(boxA.xMax, boxB.xMax) - Mathf.Max(boxA.xMin, boxB.xMin)) *
                                 Mathf.Max(0, Mathf.Min(boxA.yMax, boxB.yMax) - Mathf.Max(boxA.yMin, boxB.yMin));

        float totalArea = (boxA.width * boxA.height) + (boxB.width * boxB.height) - intersectionArea;
        return (totalArea <= 0) ? 0 : (intersectionArea / totalArea);
    }

    private void RenderDetections(Texture2D tex, List<Detection> detections)
    {
        // Clear frame by copying the raw initial source pixels
        Graphics.CopyTexture(tex, g.outputTexture);

        int texW = g.outputTexture.width;
        int texH = g.outputTexture.height;
        nmsVisualizer.ResetBBs();
        foreach (var det in detections)
        {
            // Map normalized 0-1 bounds cleanly to target resolution pixels
            // YOLO coordinates are inverted vertically relative to Unity Texture coordinates (0,0 is Bottom Left)
            int x = Mathf.RoundToInt(det.rect.x * texW);
            int y = Mathf.RoundToInt((1f - det.rect.yMax) * texH); 
            int width = Mathf.RoundToInt(det.rect.width * texW);
            int height = Mathf.RoundToInt(det.rect.height * texH);

            BoundingBox bb = new BoundingBox();
            bb.rect.x = x;
            bb.rect.y = y;
            bb.rect.width = width;
            bb.rect.height = height;
            nmsVisualizer.DisplayNmsResultsAsQuadsOne(bb);
        }

        g.outputTexture.Apply(); // Commit pixel array modifications to GPU memory
    }

    void OnDestroy()
    {
        // Critical cleanup to avoid massive memory leaks in Sentis
        g.worker?.Dispose();
    }
}
