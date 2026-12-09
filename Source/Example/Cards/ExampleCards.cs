using TESTMod.Example.Buffs;

namespace TESTMod.Example.Cards
{

    public class DiceCardSelfAbility_TEST_Draw1Next : DiceCardSelfAbilityBase
    {

        public override string[] Keywords => new string[] { "DrawCard_Keyword" };

        public override void OnUseCard()
        {
            owner.bufListDetail.AddBuf(new BattleUnitBuf_TEST_Draw1Next());
        }
    }
}
