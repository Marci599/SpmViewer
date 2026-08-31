using ImGuiNET;
using System.Linq;
using UnityEngine;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.TaskbarClock;

public class AnimationWindow : ImWindow
{
	public int ComboAnimIndex;
	readonly string[] AnimItems;
	int selectedFrame = 0;


    public AnimationWindow(MainGui m) : base(m)
	{
		Title = "Animation";
		Flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize;
		AnimItems = Model.Animations.Select(a => a.Name).Prepend("[None]").ToArray();
        if (AnimItems.Length == 2)
        {
            ComboAnimIndex = 1;
            AnimChange();
            Model.Animator.Play();
        }
        else if (AnimItems.Length > 2)
		{
            ComboAnimIndex = 2;
            AnimChange();
            Model.Animator.Play();
        }
	}

	public override void OnContent()
	{
		int prevIndex = ComboAnimIndex;



		if (ImGui.ArrowButton("anim_prev", ImGuiDir.Left)) ComboAnimIndex--;
		ImGui.SameLine();
        ImGui.Combo(" ", ref ComboAnimIndex, AnimItems, AnimItems.Length);
        ImGui.SameLine();
        if (ImGui.ArrowButton("anim_next", ImGuiDir.Right)) ComboAnimIndex++;
		ComboAnimIndex = Mathf.Clamp(ComboAnimIndex, 0, AnimItems.Length - 1);

		if (Model.Animator.Animation != null)
		{
        
            if (!Model.Animator.IsPlaying)
			{
				if (ImGui.Button("Play")) Model.Animator.Play();
			}
			else
			{
				if (ImGui.Button("Stop")) Model.Animator.Stop();
			}
            ImGui.SameLine();
			if(ImGui.InputInt("", ref selectedFrame, 1))
			{
				if(selectedFrame < 0) selectedFrame = (int)Model.Animator.Duration;
				if(selectedFrame > Model.Animator.Duration-1) selectedFrame = 0;
                Model.Animator.Curves.Evaluate(Model, selectedFrame);
            }
            ImGui.SameLine();
            ImGui.Text($"/{Model.Animator.Duration}");
        }

		if (prevIndex != ComboAnimIndex)
			AnimChange();

        ImGui.Checkbox("End with a rotate", ref Model.Animator.isStartWithRotate);
    }

	void AnimChange()
	{
		Model.Animator.Stop();

		int animIndex = ComboAnimIndex - 1;
		if (animIndex < 0)
		{
			Model.ResetVirtualModel();
			return;
		}

		Model.Animator.SetAnimation(Model.Animations[animIndex]);
	}
}