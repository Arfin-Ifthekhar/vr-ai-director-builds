// PLAN_B_WRAP: SteamVR is not available for Android (Quest stand-alone) players; compiled only in the Editor/desktop.
#if !UNITY_ANDROID || UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Valve.VR.InteractionSystem;

public class CustomInteractable : Interactable
{
    // Start is called before the first frame update
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        
    }
}

#endif
