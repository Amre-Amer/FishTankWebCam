using UnityEditor.EditorTools;
using UnityEngine;

public class GlobalsMgr : MonoBehaviour
{
    public ToolsMgr toolsMgr;
    public GameObject marker;
    public Camera cam;
    public Vector2 coords;
    public Vector2 coordsMax;
    public Vector2 coordsMin;
    public int coordsCount;

    void Awake()
    {
        
    }
}
