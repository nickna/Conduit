'use client';

import {
  Group,
  Burger,
  Text,
} from '@mantine/core';
import { UserButton } from '@clerk/nextjs';
import { ThemeToggle } from '@/components/ThemeToggle';
import { useAuth } from '@/contexts/AuthContext';

interface HeaderProps {
  mobileOpened: boolean;
  desktopOpened: boolean;
  toggleMobile: () => void;
  toggleDesktop: () => void;
}

export function Header({
  mobileOpened,
  desktopOpened,
  toggleMobile,
  toggleDesktop,
}: HeaderProps) {
  const { isAuthDisabled } = useAuth();

  return (
    <Group h="100%" px="md" justify="space-between">
      <Group>
        <Burger
          aria-label="Toggle mobile navigation"
          aria-expanded={mobileOpened}
          opened={mobileOpened}
          onClick={toggleMobile}
          hiddenFrom="sm"
          size="sm"
        />
        <Burger
          aria-label="Toggle desktop navigation"
          aria-expanded={desktopOpened}
          opened={desktopOpened}
          onClick={toggleDesktop}
          visibleFrom="sm"
          size="sm"
        />
        
        <Text size="lg" fw={600} c="blue">
          Conduit WebAdmin
        </Text>
      </Group>

      <Group>
        <ThemeToggle />
        
        {!isAuthDisabled && <UserButton />}
      </Group>
    </Group>
  );
}
