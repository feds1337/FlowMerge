package main

import (
	"errors"
	"fmt"
)

// Only the event loop can change routes. Prepare and verify everything that can
// fail locally before closing the other app or disconnecting an existing link.
type network interface {
	checkMerge() error
	startMerge() error
	stopMerge()
	prepareVPN() error
	startVPN() error
	stopVPN() error
	claim(takeOver bool) error
	otherVPN() (bool, error)
}

type controller struct {
	net                network
	merge, vpn, resume bool
}

func (c *controller) change(to string, takeOver bool) error {
	if to == "off" {
		if c.vpn {
			if err := c.net.stopVPN(); err != nil {
				return err
			}
			c.vpn = false
		}
		if c.merge {
			c.net.stopMerge()
			c.merge = false
		}
		c.resume = false
		return nil
	}
	if to != "merge" && to != "vpn" {
		return errors.New("Unknown network mode")
	}
	if to == "merge" && c.merge || to == "vpn" && c.vpn {
		return nil
	}
	other, err := c.net.otherVPN()
	if err != nil {
		return err
	}
	if other {
		return errors.New("Disconnect the other WireGuard tunnel first.")
	}
	switch to {
	case "merge":
		if err := c.net.checkMerge(); err != nil {
			return err
		}
		if err := c.net.claim(takeOver); err != nil {
			return err
		}
		if c.vpn {
			if err := c.net.stopVPN(); err != nil {
				return err
			}
			c.vpn = false
			c.resume = false
		}
		if err := c.net.startMerge(); err != nil {
			return fmt.Errorf("Could not start load balancing. %w", err)
		}
		c.merge = true
	case "vpn":
		if err := c.net.prepareVPN(); err != nil {
			return err
		}
		if err := c.net.claim(takeOver); err != nil {
			return errors.Join(err, c.net.stopVPN())
		}
		prev := c.merge || takeOver
		if c.merge {
			c.net.stopMerge()
			c.merge = false
		}
		if err := c.net.startVPN(); err != nil {
			// No silent fallback after a VPN request. Never start merging
			// against a partially configured or failing WireGuard service.
			// Start cleans up a failed service. Leave an uncertain startup
			// alone so its firewall cannot be torn down by a timeout.
			return fmt.Errorf("Could not confirm the VPN connection. %w", err)
		}
		c.vpn = true
		c.resume = prev
	}
	return nil
}
