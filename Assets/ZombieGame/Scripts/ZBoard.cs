using TMPro;
using UnityEngine;

namespace ZombieGame
{
    /// <summary>The wooden board in front of the player: title and controls, later the result.</summary>
    public class ZBoard : MonoBehaviour
    {
        public ZRig rig;
        public TextMeshPro title, body, hint;
        [Tooltip("Height when it is up, m.")] public float upHeight = 0f;
        public float downHeight = -2.6f;

        float _goal = 1f, _k = 1f;

        public void Title(int best)
        {
            title.text = "꼬마 좀비 묘지";
            Controls(best);
            hint.text = "방아쇠를 당기면 시작!";
            _goal = 1f;
        }

        string _bestLine = "";
        bool _xr;
        bool _isTitle;

        void Controls(int best)
        {
            _isTitle = true;
            _xr = rig != null && rig.XR;
            _bestLine = best > 0 ? $"\n<color=#FFE08A>최고 점수 {best}</color>" : "";
            body.text = (_xr
                ? "<color=#FFC46B>방아쇠</color>  쏘기          <color=#FFC46B>A / X</color>  권총, 기관총 바꾸기\n<color=#FFC46B>옆 버튼</color>  장전          <color=#FFC46B>B / Y</color>  진동 방식 바꾸기\n<color=#FFC46B>스틱 좌우</color>  몸 돌리기     <color=#FFC46B>스틱 위아래</color>  눈높이"
                : "<color=#FFC46B>마우스</color>  조준, 왼쪽 버튼으로 쏘기     <color=#FFC46B>Q</color>  권총, 기관총 바꾸기\n<color=#FFC46B>R</color>  장전     <color=#FFC46B>B</color>  진동 방식 바꾸기     <color=#FFC46B>V</color>  진동 화면")
                + "\n울타리를 지키고, 뒤도 돌아보세요. 폭탄 호박을 쏘면 터집니다." + _bestLine;
        }

        public void Result(bool won, ZGame g)
        {
            _isTitle = false;
            title.text = won ? "묘지에 평화가 왔다!" : "좀비에게 졌다...";
            float acc = g.guns.Shots > 0 ? 100f * g.guns.Hits / g.guns.Shots : 0f;
            body.text = $"점수 <size=150%><color=#FFE08A>{g.Score}</color></size>\n라운드 {Mathf.Min(g.WaveIndex + 1, g.waves.Count)}     잡은 좀비 {g.Kills}     최고 연속 {g.BestCombo}\n명중률 {acc:0}%     머리 명중 {g.guns.Heads}     최고 점수 {g.Best}";
            hint.text = "방아쇠를 당기면 다시 시작";
            _goal = 1f;
        }

        public void Hide() => _goal = 0f;

        void Update()
        {
            if (_isTitle && rig != null && rig.XR != _xr) Controls(PlayerPrefs.GetInt("ZombieGame.Best", 0));
            _k = Mathf.MoveTowards(_k, _goal, Time.deltaTime / 0.7f);
            float e = _goal > 0.5f ? ZMath.PopIn(_k) : ZMath.Smooth(_k);
            Vector3 p = transform.localPosition;
            p.y = Mathf.LerpUnclamped(downHeight, upHeight, e);
            transform.localPosition = p;
            if (hint != null) hint.transform.localScale = Vector3.one * (1f + 0.04f * Mathf.Sin(Time.time * 4f));
        }
    }
}
