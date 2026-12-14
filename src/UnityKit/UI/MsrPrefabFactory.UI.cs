using System;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack
{
    /// <summary>
    /// UI module prefab builder: builds the real ItemMsrRackControlMotherboard prefab with our
    /// custom MsrRackControlMotherboard component (borrowing physical mesh, collider, slot type,
    /// and thumbnail cleanly from vanilla MotherboardLogic / MotherboardComms without carrying over
    /// any old vanilla motherboard components or broken UI screen hierarchies).
    /// </summary>
    public static partial class MsrPrefabFactory
    {
        private static Thing BuildRackControlMotherboard(Thing vanillaMotherboard)
        {
            if (vanillaMotherboard == null) return null;

            var go = CreatePrefabGo(MsrPrefabNames.RackControlMotherboard, vanillaMotherboard);
            var mobo = go.AddComponent<MsrRackControlMotherboard>();

            Bounds bounds = vanillaMotherboard.Bounds.size.sqrMagnitude > 1e-5f
                ? vanillaMotherboard.Bounds
                : new Bounds(new Vector3(0f, -0.015f, 0.018f), new Vector3(0.334f, 0.231f, 0.045f));

            InitCommonThing(mobo, MsrPrefabNames.RackControlMotherboard, bounds, vanillaMotherboard);

            // Copy physical mesh & materials from vanilla motherboard (clean exact fit in Computer motherboard bay!)
            MeshFilter srcMf = vanillaMotherboard.GetComponentInChildren<MeshFilter>(includeInactive: true);
            MeshRenderer srcMr = srcMf != null ? srcMf.GetComponent<MeshRenderer>() : vanillaMotherboard.GetComponentInChildren<MeshRenderer>(includeInactive: true);
            if (srcMf != null && srcMr != null)
            {
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = srcMf.sharedMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = srcMr.sharedMaterials;
                mobo.PaintableMaterial = vanillaMotherboard.PaintableMaterial;
            }

            // Copy collider dimensions
            BoxCollider srcBox = vanillaMotherboard.GetComponentInChildren<BoxCollider>(includeInactive: true);
            var col = go.AddComponent<BoxCollider>();
            if (srcBox != null)
            {
                col.center = srcBox.center;
                col.size = srcBox.size;
            }
            else
            {
                col.center = bounds.center;
                col.size = bounds.size;
            }

            // Copy motherboard slot/item metadata so vanilla Computers accept it natively
            if (vanillaMotherboard is Item srcItem)
            {
                mobo.SlotType = srcItem.SlotType;
                mobo.SortingClass = srcItem.SortingClass;
                mobo.InventoryScale = srcItem.InventoryScale > 0f ? srcItem.InventoryScale : 0.5f;
                mobo.LocalOffSetInHand = srcItem.LocalOffSetInHand;
                mobo.LocalRotationInHand = srcItem.LocalRotationInHand;
                mobo.PaintableMaterial = srcItem.PaintableMaterial;
            }
            else
            {
                mobo.SlotType = Slot.Class.Motherboard;
                mobo.InventoryScale = 0.5f;
            }

            mobo.Screens = new List<GameObject>();
            mobo.Blueprint = vanillaMotherboard.Blueprint;
            AssignThumbnail(mobo, vanillaMotherboard.Thumbnail);
            AttachItemPhysics(mobo, mass: 1.0f);
            return mobo;
        }
    }
}
