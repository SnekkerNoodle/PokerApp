using PokerApp.Models;

namespace PokerApp.Services;

public class PokerLogic
{
    public enum PokerHandRank
    {
        HighCard,
        Pair,
        TwoPair,
        ThreeOfAKind,
        Straight,
        Flush,
        FullHouse,
        FourOfAKind,
        StraightFlush
    }

    public sealed class PokerHandValue(
        PokerHandRank rank,
        IReadOnlyList<int> tieBreakers) : IComparable<PokerHandValue>
    {
        public PokerHandRank Rank { get; } = rank;
        public IReadOnlyList<int> TieBreakers { get; } = tieBreakers;

        public int CompareTo(PokerHandValue? other)
        {
            if (other is null)
                return 1;

            var rankComparison = Rank.CompareTo(other.Rank);
            if (rankComparison != 0)
                return rankComparison;

            for (var index = 0; index < Math.Max(TieBreakers.Count, other.TieBreakers.Count); index++)
            {
                var thisValue = index < TieBreakers.Count ? TieBreakers[index] : 0;
                var otherValue = index < other.TieBreakers.Count ? other.TieBreakers[index] : 0;
                var valueComparison = thisValue.CompareTo(otherValue);
                if (valueComparison != 0)
                    return valueComparison;
            }

            return 0;
        }
    }

    public static List<(string suit, int value)> GenerateDeck()
    {
        string[] suits = ["Pi", "Ko", "Ka", "Tr"];
        List<(string, int)> deck = [];

        foreach (var suit in suits)
            for (int value = 2; value <= 14; value++)
                deck.Add((suit, value));

        return deck;
    }

    public void Shuffle(List<(string suit, int value)> deck)
    {
        var rng = new Random();
        int n = deck.Count;
        while (n > 1)
        {
            n--;
            int k = rng.Next(n + 1);
            (deck[n], deck[k]) = (deck[k], deck[n]);
        }
    }

    public List<(string suit, int value)> DealHandAdd(int numberOfCards, List<(string suit, int value)> deck, List<(string suit, int value)> hand)
    {
        if (deck.Count() >= 5)
        {   
            hand.Add(deck.Take(numberOfCards).ToList()[0]);
            deck.RemoveRange(0, numberOfCards);
            return hand;
        } else
        {
            return hand;
        }
    }

    public List<(string suit, int value)> DealHand(int numberOfCards, List<(string suit, int value)> deck)
    {
        if (numberOfCards < 0 || numberOfCards > deck.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(numberOfCards));
        }
        var hand = deck.GetRange(0, numberOfCards);
        deck.RemoveRange(0, numberOfCards);
        return hand;
    }

    public PokerHandValue EvaluateHand(
        IEnumerable<PokerCardSnapshot> holeCards,
        IEnumerable<PokerCardSnapshot> communityCards)
    {
        var cards = holeCards.Concat(communityCards).ToArray();
        if (cards.Length < 5)
            throw new ArgumentException("Legalább öt lap szükséges a pókerkéz kiértékeléséhez.");

        PokerHandValue? bestHand = null;
        for (var first = 0; first < cards.Length - 4; first++)
        for (var second = first + 1; second < cards.Length - 3; second++)
        for (var third = second + 1; third < cards.Length - 2; third++)
        for (var fourth = third + 1; fourth < cards.Length - 1; fourth++)
        for (var fifth = fourth + 1; fifth < cards.Length; fifth++)
        {
            var candidate = EvaluateFiveCardHand(
                [cards[first], cards[second], cards[third], cards[fourth], cards[fifth]]);
            if (bestHand is null || candidate.CompareTo(bestHand) > 0)
                bestHand = candidate;
        }

        return bestHand ?? throw new InvalidOperationException("Nem sikerült ötlapos pókerkezet kiértékelni.");
    }

    public static string DescribeHand(PokerHandValue hand) =>
        hand.Rank == PokerHandRank.StraightFlush && hand.TieBreakers[0] == 14
            ? "Royal flush"
            : hand.Rank switch
            {
                PokerHandRank.StraightFlush => "Színsor",
                PokerHandRank.FourOfAKind => "Póker",
                PokerHandRank.FullHouse => "Full",
                PokerHandRank.Flush => "Flush",
                PokerHandRank.Straight => "Sor",
                PokerHandRank.ThreeOfAKind => "Drill",
                PokerHandRank.TwoPair => "Két pár",
                PokerHandRank.Pair => "Pár",
                _ => "Magas lap"
            };

    public static string DescribeStage(PokerGameStage stage) =>
        stage switch
        {
            PokerGameStage.PreFlop => "Preflop",
            PokerGameStage.Flop => "Flop",
            PokerGameStage.Turn => "Turn",
            PokerGameStage.River => "River",
            PokerGameStage.Showdown => "Showdown",
            _ => stage.ToString()
        };

    private static PokerHandValue EvaluateFiveCardHand(IReadOnlyCollection<PokerCardSnapshot> hand)
    {
        var values = hand.Select(card => card.Value).OrderByDescending(value => value).ToArray();
        var groups = hand.GroupBy(card => card.Value)
            .Select(group => new { Value = group.Key, Count = group.Count() })
            .OrderByDescending(group => group.Count)
            .ThenByDescending(group => group.Value)
            .ToList();
        var isFlush = hand.Select(card => card.Suit).Distinct().Count() == 1;
        var straightHighCard = GetStraightHighCard(values);

        if (isFlush && straightHighCard > 0)
            return HandValue(PokerHandRank.StraightFlush, straightHighCard);
        if (groups[0].Count == 4)
            return HandValue(PokerHandRank.FourOfAKind, groups[0].Value, groups[1].Value);
        if (groups[0].Count == 3 && groups[1].Count == 2)
            return HandValue(PokerHandRank.FullHouse, groups[0].Value, groups[1].Value);
        if (isFlush)
            return HandValue(PokerHandRank.Flush, values);
        if (straightHighCard > 0)
            return HandValue(PokerHandRank.Straight, straightHighCard);
        if (groups[0].Count == 3)
            return HandValue(
                PokerHandRank.ThreeOfAKind,
                [groups[0].Value, .. groups.Skip(1).Select(group => group.Value)]);

        var pairs = groups.Where(group => group.Count == 2).Select(group => group.Value).ToArray();
        if (pairs.Length == 2)
            return HandValue(PokerHandRank.TwoPair, pairs[0], pairs[1], groups[2].Value);
        if (pairs.Length == 1)
            return HandValue(
                PokerHandRank.Pair,
                [pairs[0], .. groups.Where(group => group.Count == 1)
                    .Select(group => group.Value).OrderByDescending(value => value)]);

        return HandValue(PokerHandRank.HighCard, values);
    }

    private static int GetStraightHighCard(IEnumerable<int> cardValues)
    {
        var values = cardValues.Distinct().OrderByDescending(value => value).ToArray();
        if (values.Length != 5)
            return 0;

        if (values[0] - values[4] == 4)
            return values[0];
        if (values[0] == 14
            && values[1] == 5
            && values[2] == 4
            && values[3] == 3
            && values[4] == 2)
            return 5;

        return 0;
    }

    private static PokerHandValue HandValue(PokerHandRank rank, params int[] tieBreakers) =>
        new(rank, tieBreakers);
}