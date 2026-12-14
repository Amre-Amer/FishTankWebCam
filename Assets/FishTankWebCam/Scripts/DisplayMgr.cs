using Unity.VisualScripting;
using UnityEngine;

public class DisplayMgr : MonoBehaviour
{
    public GlobalsMgr g;

    void Update()
    {        
        float xmin = g.coordsMin.x;
        float ymin = g.coordsMin.y;
        float xmax = g.coordsMax.x;
        float ymax = g.coordsMax.y;
        float s = 10;
        float gx = g.coords.x;
        float gy = g.coords.y;
        float mx = (xmin + xmax) / 2;
        float my = (ymin + ymax) / 2;
        float x = gx - mx;
        float y = gy - my;
        x *= -1;
        y *= -1;
        x *= s;
        y *= s; 
        float z = g.cam.transform.position.z;
        Vector3 pos = new(x, y, z);
        g.marker.transform.position = new(pos.x, pos.y, 0);
        g.cam.transform.position = pos;
        g.cam.transform.LookAt(Vector3.zero);
        Camera.main.transform.position = g.cam.transform.position;
        Camera.main.transform.eulerAngles = g.cam.transform.eulerAngles;
    }
}
