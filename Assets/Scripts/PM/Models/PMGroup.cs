using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PM.Models
{
    public class PMGroup : PMNode
    {
        public ref Group Source => ref Model.Model.Groups[Index];
        public ref VisibilityGroup VisibilityGroup => ref Model.VirtualModel.VisibilityGroups[Source.visibilityGroupId];

        public PMGroup NextGroup;
        public PMGroup ChildGroup;

        public PMShape Shape;
        public PMGroupTransform Transform;

        public GameObject ShapeInstance;
        public PMSubShapeInstance[] SubShapeInstances;

        public bool Visible => BlockUtility.GetBool(VisibilityGroup.bVisible);

        /// <summary>Hidden by the user for the whole model, whatever the animation says.</summary>
        public bool ForceHidden;

        public override void Create()
        {
            ref Group group = ref Source;
            Name = group.name;

            if (group.shapeId >= 0)
            {
                Shape = Model.Shapes[group.shapeId];
                ShapeInstance = Shape.CreateInstance(transform, out SubShapeInstances);
            }
            Transform = new PMGroupTransform(this, group.transformBaseIndex);
            UpdateVisibility();
        }

        public void UpdateInstanceVisual()
        {
            if (Shape)
            {
                Texture2D replacement = Model.GroupTextureOverrides != null && Index < Model.GroupTextureOverrides.Length
                    ? Model.GroupTextureOverrides[Index] : null;
                foreach (PMSubShapeInstance instance in SubShapeInstances)
                {
                    instance.UpdateMesh();
                    instance.UpdateMaterial();
                    if (replacement != null && instance.Sampler)
                    {
                        Material mat = instance.MeshRenderer.sharedMaterial;
                        if (mat.mainTexture != null) // keep the original's sampling
                        {
                            replacement.wrapModeU = mat.mainTexture.wrapModeU;
                            replacement.wrapModeV = mat.mainTexture.wrapModeV;
                            replacement.filterMode = mat.mainTexture.filterMode;
                        }
                        mat.mainTexture = replacement;
                    }
                }
            }
        }

        public bool UpdateVisibility()
        {
            bool visible = Visible && !ForceHidden;
            gameObject.SetActive(visible);
            return visible;
        }
    }
}