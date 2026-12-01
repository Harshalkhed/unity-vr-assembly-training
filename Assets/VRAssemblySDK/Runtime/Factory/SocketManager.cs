using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace VRAssemblySDK.Core
{
    /// <summary>
    /// Tracks socket→part pairs for the assembly root.
    /// Sourced from VRAssemblyFactory — namespace updated, SocketTagFilter
    /// reference now uses VRAssemblySDK.Core where it lives.
    /// </summary>
    public class SocketManager : MonoBehaviour
    {
        [System.Serializable]
        public class SocketPlugPair
        {
            public GameObject socket;
            [SerializeField] public List<Plug> plugs;

            public SocketPlugPair(GameObject newSocket, Plug newPlug)
            {
                socket = newSocket;
                plugs  = new List<Plug> { newPlug };
            }
        }

        [System.Serializable]
        public class Plug
        {
            public GameObject plug;
            public Vector3    attachRotationOffset;

            public Plug(GameObject newPlug)
            {
                plug                 = newPlug;
                attachRotationOffset = Vector3.zero;
            }
        }

        public List<SocketPlugPair> socketPlugPairs = new List<SocketPlugPair>();

        private void OnValidate()
        {
            foreach (var socketPair in socketPlugPairs)
            {
                if (socketPair.socket == null) continue;

                var tagFilter = socketPair.socket.GetComponent<SocketTagFilter>();
                if (tagFilter == null) continue;

                tagFilter.targetTags.Clear();
                foreach (var plugElement in socketPair.plugs)
                {
                    if (plugElement?.plug == null) continue;

                    if (plugElement.plug.GetComponent<XRGrabInteractable>() != null)
                    {
                        if (!tagFilter.targetTags.Contains(plugElement.plug.tag))
                            tagFilter.targetTags.Add(plugElement.plug.tag);
                    }
                    else
                    {
                        UnityEngine.Debug.LogWarning(
                            $"[VRAssemblySDK] SocketManager: '{plugElement.plug.name}' has no " +
                            "XRGrabInteractable and cannot be used as a plug.");
                    }
                }
            }
        }
    }
}
