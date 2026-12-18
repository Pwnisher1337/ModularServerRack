using System;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using ModularServerRack.Models;
using ModularServerRack.UI;
using ProcMeshKit;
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
        private static Thing BuildRackControlMotherboard(Thing vanillaMotherboard) =>
            BuildMotherboardPrefab<MsrRackControlMotherboard>(MsrPrefabNames.RackControlMotherboard, vanillaMotherboard);

        private static Thing BuildMonitoringMotherboard(Thing vanillaMotherboard) =>
            BuildMotherboardPrefab<MsrMonitoringMotherboard>(MsrPrefabNames.MonitoringMotherboard, vanillaMotherboard);

        private static Thing BuildOperationsMotherboard(Thing vanillaMotherboard) =>
            BuildMotherboardPrefab<MsrOperationsMotherboard>(MsrPrefabNames.OperationsMotherboard, vanillaMotherboard);

        private static Thing BuildMotherboardPrefab<TMobo>(string prefabName, Thing vanillaMotherboard)
            where TMobo : MsrRackControlMotherboard
        {
            if (vanillaMotherboard == null) return null;

            var go = CreatePrefabGo(prefabName, vanillaMotherboard);
            var mobo = go.AddComponent<TMobo>();

            Bounds bounds = vanillaMotherboard.Bounds.size.sqrMagnitude > 1e-5f
                ? vanillaMotherboard.Bounds
                : new Bounds(new Vector3(0f, -0.015f, 0.018f), new Vector3(0.334f, 0.231f, 0.045f));

            InitCommonThing(mobo, prefabName, bounds, vanillaMotherboard);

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

        internal static Thing BuildDiagnosticCartridge(Thing vanillaCartridge)
        {
            var go = CreatePrefabGo(MsrPrefabNames.DiagnosticCartridge, vanillaCartridge);
            var cart = go.AddComponent<MsrDiagnosticCartridge>();

            MeshData data = DiagnosticCartridgeModel.Build();
            Bounds bounds = UnityMeshBridge.ToUnityBounds(data.ComputeBounds(), Vector3.zero);
            InitCommonThing(cart, MsrPrefabNames.DiagnosticCartridge, bounds, vanillaCartridge);
            cart.PaintableMaterial = null; // Locked industrial dark shell + MSR diagnostic label palette

            UnityMeshBridge.AttachMesh(go, data, Vector3.zero, out Mesh mesh);
            UnityMeshBridge.AddBoxCollider(go, "ColItem", bounds.center, bounds.size);
            AttachItemPhysics(cart, mass: 0.25f);
            cart.Blueprint = UnityMeshBridge.CreateBlueprint(MsrPrefabNames.DiagnosticCartridge, bounds, mesh, _prefabRoot.transform);

            if (vanillaCartridge is Item srcItem)
            {
                cart.SortingClass = srcItem.SortingClass;
                cart.InventoryScale = srcItem.InventoryScale > 0f ? srcItem.InventoryScale : 0.7f;
                cart.LocalOffSetInHand = srcItem.LocalOffSetInHand;
                cart.LocalRotationInHand = srcItem.LocalRotationInHand;
            }
            else
            {
                cart.SortingClass = SortingClass.Default;
                cart.InventoryScale = 0.7f;
            }
            cart.SlotType = Slot.Class.Cartridge;

            var screenGo = new GameObject("MsrDiagTabletScreen", typeof(RectTransform));
            var screenRt = screenGo.GetComponent<RectTransform>();
            screenRt.SetParent(go.transform, worldPositionStays: false);
            screenRt.anchorMin = Vector2.zero;
            screenRt.anchorMax = Vector2.one;
            screenRt.offsetMin = Vector2.zero;
            screenRt.offsetMax = Vector2.zero;
            screenGo.SetActive(false);
            cart.RectTransform = screenRt;

            return cart;
        }
    }
}
