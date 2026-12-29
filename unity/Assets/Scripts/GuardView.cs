// 복셀 건물 경비: 몸통, 두 다리, 조준 자세의 팔+소총.
using System.Collections.Generic;
using UnityEngine;

public class GuardView
{
    public readonly GameObject root;
    readonly Transform aim, legL, legR, body;
    readonly Vector3 bodyRest, aimRest;
    bool hidden;

    public GuardView(Transform parent)
    {
        var mat = Resources.Load<Material>("Mat/Guard");
        var d = MiniJson.Parse(Resources.Load<TextAsset>("Vox/guard").text).Obj();
        root = new GameObject("guard");
        root.transform.SetParent(parent, false);
        Transform Part(string name)
        {
            var p = d[name].Obj()["pivot"].Arr();
            var go = VoxMesh.Spawn("guard_" + name, mat, root.transform);
            go.transform.localPosition = new Vector3(p[0].F(), p[1].F(), p[2].F());
            return go.transform;
        }
        body = Part("body"); legL = Part("legL"); legR = Part("legR"); aim = Part("aim");
        bodyRest = body.localPosition; aimRest = aim.localPosition;
    }

    public void Destroy() { Object.Destroy(root); }

    // 1인칭: 내 몸과 다리는 숨기고 팔과 총만 보인다. kick 은 사격 반동(0..1).
    public void FirstPerson(bool on, float kick)
    {
        if (on != hidden)
        {
            hidden = on;
            body.gameObject.SetActive(!on); legL.gameObject.SetActive(!on); legR.gameObject.SetActive(!on);
        }
        aim.localPosition = aimRest - new Vector3(0, 0, on ? kick * 0.06f : 0);
    }

    // 총구 위치(월드)
    public Vector3 Muzzle => aim.TransformPoint(new Vector3(0.12f, -0.04f, 1.08f));

    public void Pose(float x, float z, float yaw, float pitch, float speed, float phase)
    {
        float mv = Mathf.Clamp01(speed / 2f);
        root.transform.localPosition = new Vector3(x, 0, z);
        root.transform.localRotation = Quaternion.Euler(0, yaw * Mathf.Rad2Deg, 0);
        aim.localRotation = Quaternion.Euler(-Mathf.Clamp(pitch, -1.2f, 0.95f) * Mathf.Rad2Deg, 0, 0);
        float sw = Mathf.Sin(phase) * 32f * mv;
        legL.localRotation = Quaternion.Euler(sw, 0, 0);
        legR.localRotation = Quaternion.Euler(-sw, 0, 0);
        body.localPosition = bodyRest + new Vector3(0, Mathf.Abs(Mathf.Cos(phase)) * 0.03f * mv, 0);
    }
}
