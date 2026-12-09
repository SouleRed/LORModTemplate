namespace TESTMod.Example.Buffs
{
    public class BattleUnitBuf_TEST_Draw1Next : BattleUnitBuf
    {
        public override void OnRoundEndTheLast()
        {
            _owner.allyCardDetail.DrawCards(1);
            Destroy();
        }
    }
}
