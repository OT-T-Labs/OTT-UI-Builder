using UnityEngine;

namespace VRPhoneUI
{
    [System.Serializable]
    public class VRPhoneUILayerConfig
    {
        public bool enable = true;

        // Atlas UV rect (x,y,w,h) in 0..1
        public Rect uvRect = new Rect(0, 0, 1, 1);

        // Screen rect (x,y,w,h) in canvas space 0..1
        public Rect screenRect = new Rect(0, 0, 1, 1);

        public float alpha = 1f;

        public bool maskEnable = false;

        // Mask rect in layer space 0..1 (x,y,w,h)
        public Rect maskRect = new Rect(0.25f, 0.25f, 0.5f, 0.5f);
    }
}
